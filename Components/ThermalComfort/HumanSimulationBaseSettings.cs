using System;
using Grasshopper.Kernel;
using NeosEnviSim.Properties;
using ThermalComfort.Core;

namespace ThermalComfort
{
    /// <summary>
    /// Simulation Base Settings - Exposes internal simulation parameters for the
    /// UTCI-Fiala multi-node thermoregulation simulator.
    ///
    /// Defines the reference environment (EqT baseline per Bröde et al. 2012:
    /// M = 135 W/m2 walking subject, v = 0.5 m/s at 10 m, RH = 50% capped at
    /// 20 hPa, adaptive clothing per Havenith et al. 2012), physiology
    /// coefficients, and transient control (exposure duration default 120 min
    /// with 30/120 min response sampling). Connect output to the Human
    /// Thermoregulation Simulator's SimBaseSet input (optional - the simulator
    /// works without it using the same defaults).
    ///
    /// Input parameter groups (from top to bottom):
    ///   0-2:  Reference environment (EqT baseline definition)
    ///   3-4:  Physiology coefficients
    ///   5-7:  Transient control (duration, time step, relaxation factor)
    /// </summary>
    public class SimulationBaseSettings : GH_Component
    {
        public SimulationBaseSettings()
            : base("Human Thermoregulation Base Settings", "SimBase",
                  "Configure parameters for the UTCI-Fiala multi-node simulation: " +
                  "reference environment (defaults to UTCI-like M=135, v=0.5, RH=50%), " +
                  "physiology coefficients, and transient control (exposure duration).",
                  "Neos", "Thermophysics")
        { }

        public override GH_Exposure Exposure => GH_Exposure.primary;
        public override Guid ComponentGuid => new Guid("4F897D09-6F47-45EB-9F4D-0EF85DA387B4");
        protected override System.Drawing.Bitmap Icon => Resources.icon_HumanSimBase;


        protected override void RegisterInputParams(GH_Component.GH_InputParamManager pManager)
        {
            // =====================================================================
            // Group 1: Reference Environment (defines EqT baseline) — indices 0-2
            // =====================================================================

            pManager.AddNumberParameter("RefMetRate", "Mref",
                "Reference metabolic rate [W/m2] for the EqT baseline (Bröde et al. 2012: " +
                "walking subject). Default: 135.",
                GH_ParamAccess.item, 135.0);
            pManager[0].Optional = true;

            pManager.AddNumberParameter("RefWindSpeed", "Vref",
                "Reference wind speed at 10 m height [m/s] for the EqT baseline. Default: 0.5.",
                GH_ParamAccess.item, 0.5);
            pManager[1].Optional = true;

            pManager.AddNumberParameter("RefRH", "RHref",
                "Reference relative humidity [%] for the EqT baseline " +
                "(vapour pressure capped at 20 hPa above 29 degC). Default: 50.",
                GH_ParamAccess.item, 50.0);
            pManager[2].Optional = true;

            // =====================================================================
            // Group 2: Physiology Coefficients — indices 3-4
            // =====================================================================

            pManager.AddNumberParameter("AgeAttenuation", "AgeAtt",
                "Thermoregulatory response attenuation factor for seniors (>65 years). " +
                "Multiplies shivering and sweating responses. " +
                "Fiala (2012): 0.75 (25% reduction). Range: 0.5-1.0 (1.0 = no attenuation).",
                GH_ParamAccess.item, 0.75);
            pManager[3].Optional = true;

            pManager.AddNumberParameter("SexMetFactor", "SexMet",
                "Female basal metabolic rate as fraction of male. ISO 8996 Annex B: 0.90. " +
                "Applied to all tissue layers' basal metabolism. Range: 0.85-0.95.",
                GH_ParamAccess.item, 0.90);
            pManager[4].Optional = true;

            // =====================================================================
            // Group 3: Transient Control — indices 5-7
            // =====================================================================

            pManager.AddNumberParameter("TransientDuration", "Tdur",
                "Duration of the transient exposure simulation [seconds]. " +
                "Default 7200 s (120 min, UTCI standard). The physiological response is " +
                "sampled at 25% and 100% of this duration (120 min -> 30/120 min sampling " +
                "per Bröde et al. 2012), so the equivalent temperature depends on the " +
                "exposure time. Range: 300-14400 s.",
                GH_ParamAccess.item, 7200.0);
            pManager[5].Optional = true;

            pManager.AddNumberParameter("TransientTimeStep", "Tdt",
                "Time step for the transient simulation [seconds]. Default 60 s. " +
                "Verify convergence against 30 s and 15 s under extreme heat/humidity. " +
                "Range: 5-600 s.",
                GH_ParamAccess.item, 60.0);
            pManager[6].Optional = true;

            pManager.AddNumberParameter("BlpRelax", "Alpha",
                "Blood pool relaxation factor [0.1-1.0]. Default 0.85. Passed to the Fiala solver.",
                GH_ParamAccess.item, 0.85);
            pManager[7].Optional = true;
        }

        protected override void RegisterOutputParams(GH_Component.GH_OutputParamManager pManager)
        {
            pManager.AddGenericParameter("SimBaseSet", "SBS",
                "Simulation base settings for custom Fiala multi-node EqT (UTCI-like) simulator. " +
                "Connect to Human Thermoregulation Simulator SimBaseSet input (optional).",
                GH_ParamAccess.item);
        }

        protected override void SolveInstance(IGH_DataAccess DA)
        {
            // --- Read inputs (all have defaults) ---
            // Group 1: Reference environment (0-2)
            double refMetRate = 135.0;     DA.GetData(0, ref refMetRate);
            double refWindSpeed = 0.5;     DA.GetData(1, ref refWindSpeed);
            double refRH = 50.0;           DA.GetData(2, ref refRH);

            // Group 2: Physiology coefficients (3-4)
            double ageAttenuation = 0.75;  DA.GetData(3, ref ageAttenuation);
            double sexMetFactor = 0.90;    DA.GetData(4, ref sexMetFactor);

            // Group 3: Transient control (5-7)
            double transientDuration = 7200.0;  DA.GetData(5, ref transientDuration);
            double transientTimeStep = 60.0;    DA.GetData(6, ref transientTimeStep);
            double blpRelax = 0.85;             DA.GetData(7, ref blpRelax);

            // --- Validation with warnings ---

            // Group 1: Reference environment
            if (refMetRate < 40 || refMetRate > 500)
                AddRuntimeMessage(GH_RuntimeMessageLevel.Warning,
                    $"RefMetRate {refMetRate:F0} outside typical range (40-500 W/m2). UTCI-like default: 135.");

            if (refWindSpeed < 0.01 || refWindSpeed > 5.0)
                AddRuntimeMessage(GH_RuntimeMessageLevel.Warning,
                    $"RefWindSpeed {refWindSpeed:F1} outside typical range (0.01-5 m/s). UTCI-like default: 0.5.");

            if (refRH < 1 || refRH > 100)
            {
                AddRuntimeMessage(GH_RuntimeMessageLevel.Warning,
                    "RefRH must be 1-100%. Clamped.");
                refRH = Math.Max(1, Math.Min(100, refRH));
            }

            // Group 2: Physiology coefficients
            if (ageAttenuation < 0 || ageAttenuation > 1.0)
            {
                AddRuntimeMessage(GH_RuntimeMessageLevel.Warning,
                    "AgeAttenuation clamped to 0-1.0 range.");
                ageAttenuation = Math.Max(0, Math.Min(1.0, ageAttenuation));
            }

            if (sexMetFactor < 0.5 || sexMetFactor > 1.0)
            {
                AddRuntimeMessage(GH_RuntimeMessageLevel.Warning,
                    "SexMetFactor clamped to 0.5-1.0 range.");
                sexMetFactor = Math.Max(0.5, Math.Min(1.0, sexMetFactor));
            }

            // Group 3: Transient control
            if (transientDuration < 300 || transientDuration > 14400)
            {
                AddRuntimeMessage(GH_RuntimeMessageLevel.Warning,
                    "TransientDuration clamped to 300-14400 s range.");
                transientDuration = Math.Max(300, Math.Min(14400, transientDuration));
            }

            if (transientTimeStep < 5 || transientTimeStep > 600)
            {
                AddRuntimeMessage(GH_RuntimeMessageLevel.Warning,
                    "TransientTimeStep clamped to 5-600 s range.");
                transientTimeStep = Math.Max(5, Math.Min(600, transientTimeStep));
            }

            if (blpRelax < 0.1 || blpRelax > 1.0)
            {
                AddRuntimeMessage(GH_RuntimeMessageLevel.Warning,
                    "BlpRelax clamped to 0.1-1.0 range.");
                blpRelax = Math.Max(0.1, Math.Min(1.0, blpRelax));
            }

            // --- Build output ---
            var settings = new SimulationSettings
            {
                // Group 1: Reference environment
                RefMetRate = refMetRate,
                RefWindSpeed = refWindSpeed,
                RefRH = refRH,

                // Group 2: Physiology coefficients
                AgeAttenuation = ageAttenuation,
                SexMetFactor = sexMetFactor,

                // Group 3: Transient control
                TransientDurationMinutes = transientDuration / 60.0, // Convert s → min
                TransientTimeStep = transientTimeStep,
                BlpRelax = blpRelax
            };

            DA.SetData(0, new GH_SimulationSettings(settings));
        }
    }
}