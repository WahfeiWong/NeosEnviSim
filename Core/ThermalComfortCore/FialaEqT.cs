using System;
using System.Collections.Generic;

namespace ThermalComfort.Core
{
    // ========================================================================
    // UTCI-like equivalent temperature (EqT) on top of the Fiala multi-node
    // model, following the UTCI concept of Bröde et al. (2012):
    //
    //   EqT = air temperature of the reference environment producing the same
    //   response index as the actual environment.
    //
    // Reference environment (Bröde et al. 2012):
    //   - mean radiant temperature = air temperature
    //   - wind speed va = 0.5 m/s at 10 m above ground
    //   - relative humidity 50%, vapour pressure capped at 20 hPa (Ta > 29 C)
    //   - reference subject: walking 1.1 m/s, M = 2.3 met (135 W/m2),
    //     adaptive clothing (Havenith et al. 2012)
    //
    // Response index: 1st principal component of 7 thermal strain variables
    // (rectal, mean skin and facial skin temperatures, sweat rate, skin
    // wettedness, skin blood flow, shivering) sampled at 30 and 120 min
    // (PCA weights from Bröde et al. 2012, Table 2). For configurable
    // exposure durations D the two sampling times are t1 = 0.25*D and
    // t2 = D, so that with the default D = 120 min the UTCI standard
    // sampling (30/120 min) is reproduced and the equivalent temperature
    // remains exposure-time dependent.
    //
    // DTS (Dynamic Thermal Sensation) per Fiala et al. (2012).
    // ========================================================================

    internal static class FialaEqT
    {
        // --------------------------------------------------------------------
        // Response index (Bröde et al. 2012, Table 2)
        // RI = sum_i sc_i * (x_i - AM_i) / SD_i
        // --------------------------------------------------------------------
        private struct PcaTerm
        {
            public double AM, SD, SC;
            public PcaTerm(double am, double sd, double sc) { AM = am; SD = sd; SC = sc; }
        }

        // early (t1) and late (t2) coefficients per variable
        private static readonly PcaTerm RectalEarly = new PcaTerm(36.99, 0.39, 0.097);
        private static readonly PcaTerm RectalLate = new PcaTerm(37.43, 1.15, 0.101);
        private static readonly PcaTerm TskmEarly = new PcaTerm(31.44, 4.09, 0.101);
        private static readonly PcaTerm TskmLate = new PcaTerm(30.18, 5.62, 0.103);
        private static readonly PcaTerm FaceEarly = new PcaTerm(22.40, 15.75, 0.087);
        private static readonly PcaTerm FaceLate = new PcaTerm(19.63, 18.77, 0.089);
        private static readonly PcaTerm SbfEarly = new PcaTerm(195.87, 330.82, 0.100);
        private static readonly PcaTerm SbfLate = new PcaTerm(247.97, 406.01, 0.099);
        private static readonly PcaTerm SweatEarly = new PcaTerm(3.61, 9.38, 0.090);
        private static readonly PcaTerm SweatLate = new PcaTerm(7.59, 14.40, 0.098);
        private static readonly PcaTerm WettEarly = new PcaTerm(10.72, 11.39, 0.076);
        private static readonly PcaTerm WettLate = new PcaTerm(17.10, 14.85, 0.070);
        private static readonly PcaTerm ShivEarly = new PcaTerm(1.18, 6.32, -0.036);
        private static readonly PcaTerm ShivLate = new PcaTerm(8.96, 23.18, -0.056);

        private static double Term(PcaTerm t, double x) => t.SC * (x - t.AM) / t.SD;

        public static double ResponseIndex(FialaSample early, FialaSample late)
        {
            return Term(RectalEarly, early.Rectal) + Term(RectalLate, late.Rectal)
                + Term(TskmEarly, early.Tskm) + Term(TskmLate, late.Tskm)
                + Term(FaceEarly, early.Face) + Term(FaceLate, late.Face)
                + Term(SbfEarly, early.SbfPct) + Term(SbfLate, late.SbfPct)
                + Term(SweatEarly, early.SweatGmin) + Term(SweatLate, late.SweatGmin)
                + Term(WettEarly, early.WettedPct) + Term(WettLate, late.WettedPct)
                + Term(ShivEarly, early.ShiverW) + Term(ShivLate, late.ShiverW);
        }

        // --------------------------------------------------------------------
        // DTS (Dynamic Thermal Sensation), Fiala et al. (2012).
        // Dynamic terms use rates of change of the mean skin temperature in
        // [K/min] and the decayed positive-rate memory (time constant
        // 1/0.681 min), consistent with the solver's sampling.
        // --------------------------------------------------------------------
        public static double ComputeDts(
            double tskm, double tHy, double tskmSet, double tHySet,
            double dTskmDtMin, double posRateMemoryMin)
        {
            double dTsk = tskm - tskmSet;
            double dThy = tHy - tHySet;
            double a = dTsk < 0 ? 0.30 : 1.08;
            // g has mathematical poles at dThy = -0.4 and dTsk = 4; keep clear
            // of them and clamp the exponent to avoid overflow (the tanh
            // saturates anyway, so the clamps do not alter the result).
            double den1 = dThy + 0.4;
            if (Math.Abs(den1) < 1e-3) den1 = den1 < 0 ? -1e-3 : 1e-3;
            double den2 = dTsk - 4.0;
            if (Math.Abs(den2) < 1e-3) den2 = den2 < 0 ? -1e-3 : 1e-3;
            double arg = -0.902 / den1 + 7.612 / den2;
            arg = Math.Max(-50.0, Math.Min(50.0, arg));
            double g = 7.94 * Math.Exp(arg);
            double rateNeg = Math.Min(0.0, dTskmDtMin);
            double dts = 3.0 * Math.Tanh(a * dTsk + g
                + (0.11 * rateNeg + 1.91 * posRateMemoryMin) / (1.0 + g));
            return Math.Max(-3.0, Math.Min(3.0, dts));
        }

        // --------------------------------------------------------------------
        // Reference environment helpers
        // --------------------------------------------------------------------
        private static FialaEnvironment ReferenceEnvironment(double ta, double wind10m, double rhPct)
        {
            // RH = 50% for Ta <= 29 C, vapour pressure capped at 20 hPa
            double pa = Math.Min(rhPct / 100.0 * FialaModel.SatVP(ta) * 100.0, 2000.0);
            return new FialaEnvironment
            {
                AirTemp = ta,
                MRT = ta,
                VapourPressurePa = pa,
                Wind10m = wind10m
            };
        }

        private static FialaRunConfig ReferenceSubject(SimulationSettings ss, double durationMin, double dtSec)
        {
            return new FialaRunConfig
            {
                ActMet = ss.RefMetRate / 58.2,
                WalkSpeed = 1.1, // walking 4 km/h (Bröde et al. 2012)
                Sitting = false,
                IclM2KW = -1.0, // adaptive UTCI clothing (Havenith et al. 2012)
                Im = 0.38,
                SexMetFactor = 1.0,
                AgeAttenuation = 1.0,
                BlpRelax = Math.Max(0.1, Math.Min(1.0, ss.BlpRelax)),
                DurationMin = durationMin,
                DtSec = dtSec
            };
        }

        // --------------------------------------------------------------------
        // Reference response curve, pre-computed once per (duration, time step)
        // and cached. Grid: air temperature -50 .. +70 degC in 0.5 K steps.
        // --------------------------------------------------------------------
        private sealed class ReferenceCurve
        {
            public double GridMin;
            public double GridStep;
            public double[] Index; // response index per grid point, isotonised
        }

        private static readonly object CurveLock = new object();
        private static readonly Dictionary<string, ReferenceCurve> Curves =
            new Dictionary<string, ReferenceCurve>();

        private const double GridMin = -50.0;
        private const double GridMax = 70.0;
        private const double GridStep = 0.5;

        private static ReferenceCurve GetCurve(SimulationSettings ss, double durationMin, double dtSec)
        {
            string key = $"{durationMin:F3}|{dtSec:F3}|{ss.RefMetRate:F1}|{ss.RefWindSpeed:F2}|{ss.RefRH:F1}|{ss.BlpRelax:F2}";
            lock (CurveLock)
            {
                if (Curves.TryGetValue(key, out var cached))
                    return cached;

                var cfg = ReferenceSubject(ss, durationMin, dtSec);
                double[] sampleTimes = { 0.25 * durationMin, durationMin };
                int n = (int)Math.Round((GridMax - GridMin) / GridStep) + 1;
                var idx = new double[n];
                var anatomy = FialaModel.Anatomy;
                var neutral = FialaModel.Neutral;
                for (int i = 0; i < n; i++)
                {
                    double ta = GridMin + i * GridStep;
                    var env = ReferenceEnvironment(ta, ss.RefWindSpeed, ss.RefRH);
                    var run = FialaModel.Run(anatomy, env, cfg, sampleTimes, neutral);
                    idx[i] = run.Failed
                        ? (i > 0 ? idx[i - 1] : ResponseIndex(new FialaSample(), new FialaSample()))
                        : ResponseIndex(run.SampleEarly, run.SampleLate);
                }
                // The response index is physically monotone in air temperature;
                // enforce it (pool adjacent violators, forward pass).
                for (int i = 1; i < n; i++)
                    if (idx[i] < idx[i - 1]) idx[i] = idx[i - 1];

                var curve = new ReferenceCurve { GridMin = GridMin, GridStep = GridStep, Index = idx };
                Curves[key] = curve;
                return curve;
            }
        }

        // Inverse interpolation of the response index in the reference curve.
        private static double EqTFromCurve(ReferenceCurve curve, double index)
        {
            var idx = curve.Index;
            int n = idx.Length;
            double step = curve.GridStep;
            double Slope(int i) => (idx[Math.Min(i + 1, n - 1)] - idx[Math.Max(i - 1, 0)]) /
                                   ((Math.Min(i + 1, n - 1) - Math.Max(i - 1, 0)) * step);

            if (index <= idx[0])
            {
                double s = Math.Max(Slope(0), 1e-6);
                return curve.GridMin + (index - idx[0]) / s;
            }
            if (index >= idx[n - 1])
            {
                double s = Math.Max(Slope(n - 1), 1e-6);
                return curve.GridMin + (n - 1) * step + (index - idx[n - 1]) / s;
            }
            // Binary search for the bracketing interval
            int lo = 0, hi = n - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (idx[mid] <= index) lo = mid; else hi = mid;
            }
            double f = (index - idx[lo]) / Math.Max(idx[hi] - idx[lo], 1e-12);
            return curve.GridMin + (lo + f) * step;
        }

        // --------------------------------------------------------------------
        // Public entry: simulate actual environment and compute EqT + DTS.
        // --------------------------------------------------------------------
        public static UtciResultSet Simulate(UtciWeatherSet w, UtciHumanSet h, SimulationSettings ss)
        {
            var result = new UtciResultSet
            {
                EquivalentTemperature = double.NaN,
                DTS = double.NaN,
                MeanSkinTemp = double.NaN,
                CoreTemp = double.NaN,
                RectalTemp = double.NaN,
                SweatRate = double.NaN,
                Shivering = double.NaN
            };

            double durationMin = Math.Max(5.0, Math.Min(720.0, ss.TransientDurationMinutes));
            double dtSec = Math.Max(5.0, Math.Min(600.0, ss.TransientTimeStep));

            var env = new FialaEnvironment
            {
                AirTemp = w.AirTemp,
                MRT = w.MRT,
                VapourPressurePa = w.VapourPressure * 100.0, // hPa -> Pa
                // The Human Thermal Environment component supplies wind at 1.5 m
                // pedestrian height; the Fiala/UTCI model works with the 10 m
                // meteorological wind. Convert via the Oke (1987) log profile
                // (z0 = 0.01 m), so that the internal profile reproduces the
                // pedestrian-level wind at body-element heights.
                Wind10m = w.WindSpeed
                    * Math.Log(10.0 / 0.01) / Math.Log(1.5 / 0.01)
            };
            var cfg = new FialaRunConfig
            {
                ActMet = h.MetRate / 58.2,
                WalkSpeed = Math.Max(0.0, h.WalkSpeed),
                Sitting = h.Posture == 1,
                IclM2KW = Math.Max(0.0, h.CloValue) * 0.155, // clo -> m2K/W
                Im = 0.38,
                SexMetFactor = h.Sex == 1 ? ss.SexMetFactor : 1.0,
                AgeAttenuation = h.Age > 65.0 ? ss.AgeAttenuation : 1.0,
                BlpRelax = Math.Max(0.1, Math.Min(1.0, ss.BlpRelax)),
                DurationMin = durationMin,
                DtSec = dtSec
            };

            double[] sampleTimes = { 0.25 * durationMin, durationMin };
            var neutral = FialaModel.Neutral;
            var run = FialaModel.Run(FialaModel.Anatomy, env, cfg, sampleTimes, neutral);
            if (run.Failed)
                return result; // all outputs stay NaN (fail loudly)

            double indexActual = ResponseIndex(run.SampleEarly, run.SampleLate);
            var curve = GetCurve(ss, durationMin, dtSec);
            double eqT = EqTFromCurve(curve, indexActual);

            double dts = ComputeDts(
                run.Tskm, run.THy, neutral.TskmSet, neutral.THySet,
                run.LastDTskDtMin, run.PosRateMemory);

            result.EquivalentTemperature = eqT;
            result.DTS = dts;
            result.MeanSkinTemp = run.Tskm;
            result.CoreTemp = run.THy;
            result.RectalTemp = run.TRectal;
            result.LastDTskDt = run.LastDTskDtMin / 60.0;   // K/min -> K/s
            result.TauPosMemory = run.PosRateMemory / 60.0; // K/min -> K/s
            result.SweatRate = run.SweatGmin;
            result.Shivering = run.ShiverW;
            result.SkinBloodFlow = run.SbfLmin;
            result.SkinWettedness = run.Wetted;
            result.Q_convection = run.QConv;
            result.Q_radiation = run.QRad;
            result.Q_evaporation = run.QEvap;
            result.Q_respiration = run.QResp;
            result.Q_metabolism = run.QMet;
            result.Q_storage = run.QMet - (run.QConv + run.QRad + run.QEvap + run.QResp);
            return result;
        }

        // Self-check data for the component: published Fiala neutral state is
        // Tsk,m = 34.3 degC and T_hy = 37.0 degC (Fiala 1999).
        public static void GetNeutralState(out double tskmSet, out double tHySet, out double tRectalSet)
        {
            var n = FialaModel.Neutral;
            tskmSet = n.TskmSet;
            tHySet = n.THySet;
            tRectalSet = n.TRectalSet;
        }
    }
}
