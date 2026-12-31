using System;
using System.Collections.Generic;
using System.Linq;

namespace ThermalComfort.Core
{
    // ========================================================================
    // Fiala multi-node human thermoregulation model (UTCI-Fiala)
    //
    // Faithful re-implementation of the UTCI-Fiala model from the primary
    // literature:
    //   [1] Fiala, D., Lomas, K.J., Stohrer, M. (1999). A computer model of
    //       human thermoregulation for a wide range of environmental
    //       conditions: the passive system. J Appl Physiol 87:1957-1972.
    //       (Body construction, tissue properties Table 2, bioheat equation,
    //        counter-current heat exchange, environmental heat exchange)
    //   [2] Fiala, D., Lomas, K.J., Stohrer, M. (2001). Computer prediction of
    //       human thermoregulatory and temperature responses to a wide range
    //       of environmental conditions. Int J Biometeorol 45:143-159.
    //       (Active system control equations SH/CS/DL/SW)
    //   [3] Fiala, D., Havenith, G., Bröde, P., Kampmann, B., Jendritzky, G.
    //       (2012). UTCI-Fiala multi-node model of human heat transfer and
    //       temperature regulation. Int J Biometeorol 56:429-441.
    //       (UTCI configuration, control equations, DTS, distribution
    //        coefficients Table 4)
    //   [4] Havenith, G. et al. (2012). The UTCI-Clothing model.
    //       Int J Biometeorol 56:461-470.
    //       (Adaptive clothing insulation, wind/walking corrections)
    //   [5] Bröde, P. et al. (2012). Deriving the operational procedure for
    //       the Universal Thermal Climate Index (UTCI). Int J Biometeorol
    //       56:481-494. (Reference environment, response index PCA weights)
    //
    // Body layout (Fiala 1999 Table 2): 10 unique body elements (bilateral
    // limbs combined as single cylinders, exactly as published):
    //   Head (hemisphere), Face (cylinder sector 210 deg), Neck, Shoulders
    //   (sector 130 deg), Thorax, Abdomen, Arms (both), Hands (both),
    //   Legs (both), Feet (both).
    // Each element consists of concentric annular tissue layers with the
    // published outer radii and node counts. Skin is split into inner skin
    // (perfused, metabolic) and outer skin (no perfusion, no metabolism,
    // vapour barrier) per Weinbaum et al. (1984).
    //
    // Regulatory setpoints (T_sk,m,set, T_hy,set, local tissue setpoints T_0)
    // are obtained by an internal steady-state simulation of the published
    // thermo-neutral condition (30 degC, Tsr = Ta, v = 0.05 m/s, rh = 40%,
    // nude, reclining 0.8 met; Fiala 1999 Table 3), exactly as in the
    // original model: regulatory responses vanish at the neutral state by
    // construction.
    // ========================================================================

    #region Anatomy (Fiala 1999 Table 2)

    internal enum FialaTissue
    {
        Brain, Lung, BoneHead, Bone, Muscle, Viscera, Fat, SkinInner, SkinOuter
    }

    internal static class FialaTissueProps
    {
        // Fiala 1999 Table 2: k [W/mK], rho [kg/m3], c [J/kgK], q_m0 [W/m3].
        public static void Get(FialaTissue t, out double k, out double rho, out double c, out double qm0)
        {
            switch (t)
            {
                case FialaTissue.Brain:     k = 0.49; rho = 1080; c = 3850; qm0 = 13400; break;
                case FialaTissue.Lung:      k = 0.28; rho = 550;  c = 3718; qm0 = 600;   break;
                case FialaTissue.BoneHead:  k = 1.16; rho = 1500; c = 1591; qm0 = 0;     break;
                case FialaTissue.Bone:      k = 0.75; rho = 1357; c = 1700; qm0 = 0;     break;
                case FialaTissue.Muscle:    k = 0.42; rho = 1085; c = 3768; qm0 = 684;   break;
                case FialaTissue.Viscera:   k = 0.53; rho = 1000; c = 3697; qm0 = 4100;  break;
                case FialaTissue.Fat:       k = 0.16; rho = 850;  c = 2300; qm0 = 58;    break;
                case FialaTissue.SkinInner: k = 0.47; rho = 1085; c = 3680; qm0 = 368;   break;
                default:                    k = 0.47; rho = 1085; c = 3680; qm0 = 0;     break; // SkinOuter
            }
        }
    }

    internal sealed class FialaLayerDef
    {
        public FialaTissue Tissue;
        public double ROuter; // [m] outer radius of the layer
        public int Nodes;     // node count in layer (Fiala 1999 Table 2, column N)
        public double Wbl0;   // [1/s] basal blood perfusion of the layer
    }

    internal sealed class FialaNode
    {
        public FialaTissue Tissue;
        public double R;        // [m] node radius (outer edge, Fiala convention)
        public double Volume;   // [m3]
        public double K, Rho, C;
        public double Qm0;      // [W/m3] basal metabolism
        public double Wbl0;     // [1/s] basal blood perfusion (0 if not perfused)
        public double Cap;      // [J/K] heat capacitance
        public double T0;       // [degC] neutral-state setpoint temperature
        // Runtime (per step)
        public double QmCur;    // [W/m3] actual metabolism
        public double BetaCur;  // [W/m3K] actual perfusion heat capacity rate
    }

    internal sealed class FialaElement
    {
        public string Name;
        public bool Sphere;
        public double Length;       // [m] cylinder length (1 for sphere)
        public double SectorFrac;   // central angle fraction (head 0.5, face 210/360, shoulders 130/360)
        public double RCore;        // [m] isothermal core radius (0 except head: 0.04 m)
        public double SurfaceArea;  // [m2] anatomical surface area (UTCI-Fiala 2012 Table 1)
        public double Height;       // [m] centre height above ground (standing, 1.75 m body)
        public double Hx;           // [W/K] counter-current heat exchange coefficient
        public double ANat, AFor, AMix; // mixed convection coefficients (Wang 1990)
        public double ViewStand, ViewSit;   // mean view factors to the environment
        public double ASk;          // skin sensitivity coefficient (mean skin temperature)
        public double ASw, ADl, ACs, ASh;   // sweat/dilatation/constriction/shivering distribution
        public double CwStand, CwSit;       // workload distribution (standing/sedentary)
        public double SkinWbl0Lsm3; // [L/s/m3] basal skin blood perfusion
        public FialaLayerDef[] Layers;

        // Derived
        public FialaNode[] Nodes;
        public double R;            // [m] outer (surface) radius
        public double Vmus;         // [m3] muscle volume
        public double VskinInner;   // [m3] inner skin volume
        public double Beta0SkinWK;  // [W/K] basal skin blood flow heat capacity rate
        public int FirstOuterSkin;  // node index where outer skin starts
        public double[] Cond;       // [W/K] conductance between node i-1 and i

        // Runtime state
        public double SweatProdKgS; // [kg/s] local sweat production
        public double EvapCur;      // [W/m2] actual evaporative heat loss
        public double PskCur;       // [Pa] vapour pressure at the skin surface
        public double PskSatCur;    // [Pa] saturation pressure at skin temperature
        public double ReCur;        // [m2Pa/W] clothing evaporative resistance
        public double PaCur;        // [Pa] ambient vapour pressure

        public void Build()
        {
            var nodes = new List<FialaNode>();
            double rIn = RCore;
            foreach (var lay in Layers)
            {
                double dr = (lay.ROuter - rIn) / lay.Nodes;
                for (int j = 0; j < lay.Nodes; j++)
                {
                    rIn += dr;
                    var node = new FialaNode
                    {
                        Tissue = lay.Tissue,
                        R = rIn,
                        Wbl0 = lay.Wbl0
                    };
                    FialaTissueProps.Get(lay.Tissue, out node.K, out node.Rho, out node.C, out node.Qm0);
                    nodes.Add(node);
                }
            }
            Nodes = nodes.ToArray();
            R = rIn;

            // Split skin nodes into inner (perfused, metabolic) and outer halves.
            int idxSkin0 = -1, nSkinTotal = 0;
            for (int i = 0; i < Nodes.Length; i++)
                if (Nodes[i].Tissue == FialaTissue.SkinInner)
                {
                    if (idxSkin0 < 0) idxSkin0 = i;
                    nSkinTotal++;
                }
            int nInner = (nSkinTotal + 1) / 2;
            FirstOuterSkin = idxSkin0 < 0 ? Nodes.Length : idxSkin0 + nInner;
            for (int i = FirstOuterSkin; i < Nodes.Length; i++)
            {
                Nodes[i].Tissue = FialaTissue.SkinOuter;
                Nodes[i].Qm0 = 0;
                Nodes[i].Wbl0 = 0;
            }
            ComputeGeometry();
        }

        private void ComputeGeometry()
        {
            int n = Nodes.Length;
            double pi = Math.PI;
            var face = new double[n + 1];
            face[0] = RCore;
            for (int i = 0; i < n - 1; i++)
                face[i + 1] = 0.5 * (Nodes[i].R + Nodes[i + 1].R);
            face[n] = Nodes[n - 1].R;

            for (int i = 0; i < n; i++)
            {
                double f0 = face[i], f1 = face[i + 1];
                double vol = Sphere
                    ? 4.0 / 3.0 * pi * (f1 * f1 * f1 - f0 * f0 * f0) * SectorFrac
                    : pi * (f1 * f1 - f0 * f0) * Length * SectorFrac;
                Nodes[i].Volume = vol;
                if (Nodes[i].Tissue == FialaTissue.Muscle) Vmus += vol;
                if (Nodes[i].Tissue == FialaTissue.SkinInner) VskinInner += vol;
            }
            Cond = new double[n];
            for (int i = 1; i < n; i++)
            {
                double fm = face[i];
                double dIn = fm - Nodes[i - 1].R;
                double dOut = Nodes[i].R - fm;
                double area = Sphere ? 4.0 * pi * fm * fm * SectorFrac
                                     : 2.0 * pi * fm * Length * SectorFrac;
                double res = dIn / Nodes[i - 1].K + dOut / Nodes[i].K;
                Cond[i] = res > 1e-12 ? area / res : 0.0;
            }
            foreach (var nd in Nodes)
                nd.Cap = nd.Rho * nd.C * nd.Volume;
            Beta0SkinWK = FialaModel.BloodRhoC * SkinWbl0Lsm3 * 1e-3 * VskinInner;
        }
    }

    internal static class FialaAnatomy
    {
        // Builds the 10 unique body elements per Fiala 1999 Table 2 (passive
        // system) with UTCI-Fiala 2012 Table 4 distribution coefficients.
        public static FialaElement[] Build()
        {
            const double M = 1e-2;      // cm -> m
            const double LSM3 = 1e-3;   // L/s/m3 -> 1/s

            var elements = new List<FialaElement>
            {
                // Head (hemisphere): Brain r=8.60 N=5, Bone r=10.05 N=2,
                // Fat r=10.20 N=2, Skin r=10.40 N=4. Core radius 4 cm.
                new FialaElement
                {
                    Name = "Head", Sphere = true, Length = 1.0, SectorFrac = 0.5,
                    RCore = 4.0 * M, SurfaceArea = 0.068, Height = 1.70, Hx = 0.0,
                    ANat = 3.0, AFor = 113.0, AMix = -5.65,
                    ViewStand = (10.0 * 1.00 + 170.0 * 0.90) / 180.0,
                    ViewSit = (10.0 * 1.00 + 170.0 * 0.90) / 180.0,
                    ASk = 0.0835, ASw = 0.0570, ADl = 0.0550, ACs = 0.0040, ASh = 0.0000,
                    CwStand = 0.0000, CwSit = 0.0000,
                    SkinWbl0Lsm3 = 5.48,
                    Layers = new[]
                    {
                        new FialaLayerDef { Tissue = FialaTissue.Brain,     ROuter = 8.60 * M,  Nodes = 5, Wbl0 = 10.132 * LSM3 },
                        new FialaLayerDef { Tissue = FialaTissue.BoneHead,  ROuter = 10.05 * M, Nodes = 2, Wbl0 = 0 },
                        new FialaLayerDef { Tissue = FialaTissue.Fat,       ROuter = 10.20 * M, Nodes = 2, Wbl0 = 0.0036 * LSM3 },
                        new FialaLayerDef { Tissue = FialaTissue.SkinInner, ROuter = 10.40 * M, Nodes = 4, Wbl0 = 5.48 * LSM3 },
                    }
                },
                // Face (cylinder, sector 210 deg): Muscle r=2.68 N=1, Bone r=5.42 N=1,
                // Muscle r=6.80 N=1, Fat r=7.60 N=2, Skin r=7.80 N=2.
                new FialaElement
                {
                    Name = "Face", Sphere = false, Length = 9.84 * M, SectorFrac = 210.0 / 360.0,
                    RCore = 0, SurfaceArea = 0.028, Height = 1.65, Hx = 0.0,
                    ANat = 3.0, AFor = 113.0, AMix = -5.65,
                    ViewStand = 0.90, ViewSit = 0.90,
                    ASk = 0.0418, ASw = 0.0240, ADl = 0.0460, ACs = 0.0313, ASh = 0.0020,
                    CwStand = 0.0000, CwSit = 0.0000,
                    SkinWbl0Lsm3 = 11.17,
                    Layers = new[]
                    {
                        new FialaLayerDef { Tissue = FialaTissue.Muscle,    ROuter = 2.68 * M, Nodes = 1, Wbl0 = 0.538 * LSM3 },
                        new FialaLayerDef { Tissue = FialaTissue.BoneHead,  ROuter = 5.42 * M, Nodes = 1, Wbl0 = 0 },
                        new FialaLayerDef { Tissue = FialaTissue.Muscle,    ROuter = 6.80 * M, Nodes = 1, Wbl0 = 0.538 * LSM3 },
                        new FialaLayerDef { Tissue = FialaTissue.Fat,       ROuter = 7.60 * M, Nodes = 2, Wbl0 = 0.0036 * LSM3 },
                        new FialaLayerDef { Tissue = FialaTissue.SkinInner, ROuter = 7.80 * M, Nodes = 2, Wbl0 = 11.17 * LSM3 },
                    }
                },
                // Neck: Bone r=1.90 N=1, Muscle r=5.46 N=4, Fat r=5.56 N=2, Skin r=5.67 N=4.
                new FialaElement
                {
                    Name = "Neck", Sphere = false, Length = 8.42 * M, SectorFrac = 1.0,
                    RCore = 0, SurfaceArea = 0.030, Height = 1.55, Hx = 0.0,
                    ANat = 1.6, AFor = 130.0, AMix = -6.50,
                    ViewStand = 0.725, ViewSit = 0.725,
                    ASk = 0.0417, ASw = 0.0270, ADl = 0.0310, ACs = 0.0140, ASh = 0.0020,
                    CwStand = 0.0120, CwSit = 0.0300,
                    SkinWbl0Lsm3 = 6.80,
                    Layers = new[]
                    {
                        new FialaLayerDef { Tissue = FialaTissue.Bone,      ROuter = 1.90 * M, Nodes = 1, Wbl0 = 0 },
                        new FialaLayerDef { Tissue = FialaTissue.Muscle,    ROuter = 5.46 * M, Nodes = 4, Wbl0 = 0.538 * LSM3 },
                        new FialaLayerDef { Tissue = FialaTissue.Fat,       ROuter = 5.56 * M, Nodes = 2, Wbl0 = 0.0036 * LSM3 },
                        new FialaLayerDef { Tissue = FialaTissue.SkinInner, ROuter = 5.67 * M, Nodes = 4, Wbl0 = 6.80 * LSM3 },
                    }
                },
                // Shoulders (sector 130 deg): Bone r=3.70 N=1, Muscle r=3.90 N=2,
                // Fat r=4.40 N=2, Skin r=4.60 N=2. hx = 0.8 W/K.
                new FialaElement
                {
                    Name = "Shoulders", Sphere = false, Length = 32.0 * M, SectorFrac = 130.0 / 360.0,
                    RCore = 0, SurfaceArea = 0.033, Height = 1.45, Hx = 0.80,
                    ANat = 5.9, AFor = 216.0, AMix = -10.80,
                    ViewStand = 0.90, ViewSit = 0.90,
                    ASk = 0.0300, ASw = 0.0300, ADl = 0.0200, ACs = 0.0150, ASh = 0.0002,
                    CwStand = 0.0220, CwSit = 0.0500,
                    SkinWbl0Lsm3 = 1.01,
                    Layers = new[]
                    {
                        new FialaLayerDef { Tissue = FialaTissue.Bone,      ROuter = 3.70 * M, Nodes = 1, Wbl0 = 0 },
                        new FialaLayerDef { Tissue = FialaTissue.Muscle,    ROuter = 3.90 * M, Nodes = 2, Wbl0 = 0.538 * LSM3 },
                        new FialaLayerDef { Tissue = FialaTissue.Fat,       ROuter = 4.40 * M, Nodes = 2, Wbl0 = 0.0036 * LSM3 },
                        new FialaLayerDef { Tissue = FialaTissue.SkinInner, ROuter = 4.60 * M, Nodes = 2, Wbl0 = 1.01 * LSM3 },
                    }
                },
                // Thorax: Lung r=7.73 N=1 (perfused by the cardiac output),
                // Bone r=8.91 N=3, Muscle r=12.34 N=3, Fat r=12.68 N=6, Skin r=12.90 N=6.
                new FialaElement
                {
                    Name = "Thorax", Sphere = false, Length = 30.6 * M, SectorFrac = 1.0,
                    RCore = 0, SurfaceArea = 0.248, Height = 1.30, Hx = 0.0,
                    ANat = 0.5, AFor = 180.0, AMix = -7.40,
                    ViewStand = (150.0 * 0.90 + 150.0 * 0.95 + 60.0 * 0.10) / 360.0,
                    ViewSit = (150.0 * 0.80 + 150.0 * 0.95 + 60.0 * 0.05) / 360.0,
                    ASk = 0.1290, ASw = 0.2200, ADl = 0.1410, ACs = 0.0002, ASh = 0.6305,
                    CwStand = 0.0700, CwSit = 0.1200,
                    SkinWbl0Lsm3 = 1.58,
                    Layers = new[]
                    {
                        new FialaLayerDef { Tissue = FialaTissue.Lung,      ROuter = 7.73 * M,  Nodes = 1, Wbl0 = -1.0 }, // cardiac output, assigned after Build
                        new FialaLayerDef { Tissue = FialaTissue.Bone,      ROuter = 8.91 * M,  Nodes = 3, Wbl0 = 0 },
                        new FialaLayerDef { Tissue = FialaTissue.Muscle,    ROuter = 12.34 * M, Nodes = 3, Wbl0 = 0.538 * LSM3 },
                        new FialaLayerDef { Tissue = FialaTissue.Fat,       ROuter = 12.68 * M, Nodes = 6, Wbl0 = 0.0036 * LSM3 },
                        new FialaLayerDef { Tissue = FialaTissue.SkinInner, ROuter = 12.90 * M, Nodes = 6, Wbl0 = 1.58 * LSM3 },
                    }
                },
                // Abdomen: Viscera r=7.85 N=1, Bone r=8.34 N=3, Muscle r=10.90 N=3,
                // Fat r=12.44 N=6, Skin r=12.60 N=6.
                new FialaElement
                {
                    Name = "Abdomen", Sphere = false, Length = 55.2 * M, SectorFrac = 1.0,
                    RCore = 0, SurfaceArea = 0.230, Height = 1.00, Hx = 0.0,
                    ANat = 1.2, AFor = 180.0, AMix = -9.00,
                    ViewStand = (150.0 * 0.90 + 150.0 * 0.95 + 60.0 * 0.30) / 360.0,
                    ViewSit = (150.0 * 0.80 + 150.0 * 0.95 + 60.0 * 0.20) / 360.0,
                    ASk = 0.1210, ASw = 0.2030, ADl = 0.1610, ACs = 0.0205, ASh = 0.2400,
                    CwStand = 0.1910, CwSit = 0.4600,
                    SkinWbl0Lsm3 = 1.44,
                    Layers = new[]
                    {
                        new FialaLayerDef { Tissue = FialaTissue.Viscera,   ROuter = 7.85 * M,  Nodes = 1, Wbl0 = 4.31 * LSM3 },
                        new FialaLayerDef { Tissue = FialaTissue.Bone,      ROuter = 8.34 * M,  Nodes = 3, Wbl0 = 0 },
                        new FialaLayerDef { Tissue = FialaTissue.Muscle,    ROuter = 10.90 * M, Nodes = 3, Wbl0 = 0.538 * LSM3 },
                        new FialaLayerDef { Tissue = FialaTissue.Fat,       ROuter = 12.44 * M, Nodes = 6, Wbl0 = 0.0036 * LSM3 },
                        new FialaLayerDef { Tissue = FialaTissue.SkinInner, ROuter = 12.60 * M, Nodes = 6, Wbl0 = 1.44 * LSM3 },
                    }
                },
                // Arms (both, L=127.4 cm): Bone r=1.53 N=1, Muscle r=3.43 N=3,
                // Fat r=4.01 N=6, Skin r=4.18 N=6. hx = 4.13 W/K.
                new FialaElement
                {
                    Name = "Arms", Sphere = false, Length = 127.4 * M, SectorFrac = 1.0,
                    RCore = 0, SurfaceArea = 0.172 + 0.161, Height = 1.10, Hx = 4.13,
                    ANat = 8.27, AFor = 216.0, AMix = -10.80,
                    ViewStand = (135.0 * 0.85 + 135.0 * 0.90 + 90.0 * 0.20) / 360.0,
                    ViewSit = (135.0 * 0.75 + 135.0 * 0.80 + 90.0 * 0.10) / 360.0,
                    ASk = 0.1800, ASw = 0.0800 + 0.0750, ADl = 0.0410 + 0.0540,
                    ACs = 0.1020 + 0.1345, ASh = 0.0240 + 0.0160,
                    CwStand = 0.0480 + 0.0320, CwSit = 0.1900,
                    SkinWbl0Lsm3 = 1.10,
                    Layers = new[]
                    {
                        new FialaLayerDef { Tissue = FialaTissue.Bone,      ROuter = 1.53 * M, Nodes = 1, Wbl0 = 0 },
                        new FialaLayerDef { Tissue = FialaTissue.Muscle,    ROuter = 3.43 * M, Nodes = 3, Wbl0 = 0.538 * LSM3 },
                        new FialaLayerDef { Tissue = FialaTissue.Fat,       ROuter = 4.01 * M, Nodes = 6, Wbl0 = 0.0036 * LSM3 },
                        new FialaLayerDef { Tissue = FialaTissue.SkinInner, ROuter = 4.18 * M, Nodes = 6, Wbl0 = 1.10 * LSM3 },
                    }
                },
                // Hands (both, L=62 cm): Bone r=0.70 N=1, Muscle r=1.74 N=2,
                // Fat r=2.04 N=2, Skin r=2.26 N=4. hx = 0.57 W/K.
                new FialaElement
                {
                    Name = "Hands", Sphere = false, Length = 62.0 * M, SectorFrac = 1.0,
                    RCore = 0, SurfaceArea = 0.088, Height = 0.85, Hx = 0.57,
                    ANat = 8.27, AFor = 216.0, AMix = -10.80,
                    ViewStand = (180.0 * 0.80 + 180.0 * 0.20) / 360.0,
                    ViewSit = (180.0 * 0.80 + 180.0 * 0.10) / 360.0,
                    ASk = 0.0900, ASw = 0.0310, ADl = 0.1210, ACs = 0.1150, ASh = 0.0020,
                    CwStand = 0.0150, CwSit = 0.0200,
                    SkinWbl0Lsm3 = 4.54,
                    Layers = new[]
                    {
                        new FialaLayerDef { Tissue = FialaTissue.Bone,      ROuter = 0.70 * M, Nodes = 1, Wbl0 = 0 },
                        new FialaLayerDef { Tissue = FialaTissue.Muscle,    ROuter = 1.74 * M, Nodes = 2, Wbl0 = 0.538 * LSM3 },
                        new FialaLayerDef { Tissue = FialaTissue.Fat,       ROuter = 2.04 * M, Nodes = 2, Wbl0 = 0.0036 * LSM3 },
                        new FialaLayerDef { Tissue = FialaTissue.SkinInner, ROuter = 2.26 * M, Nodes = 4, Wbl0 = 4.54 * LSM3 },
                    }
                },
                // Legs (both, L=139 cm): Bone r=2.20 N=1, Muscle r=4.80 N=6,
                // Fat r=5.33 N=6, Skin r=5.53 N=6. hx = 6.90 W/K.
                new FialaElement
                {
                    Name = "Legs", Sphere = false, Length = 139.0 * M, SectorFrac = 1.0,
                    RCore = 0, SurfaceArea = 0.258 + 0.221, Height = 0.75, Hx = 6.90,
                    ANat = 5.3, AFor = 220.0, AMix = -11.00,
                    ViewStand = (150.0 * 0.90 + 150.0 * 0.90 + 60.0 * 0.65) / 360.0,
                    ViewSit = (150.0 * 0.85 + 150.0 * 0.95 + 60.0 * 0.10) / 360.0,
                    ASk = 0.2080, ASw = 0.1170 + 0.1010, ADl = 0.0950 + 0.1340,
                    ACs = 0.1360 + 0.2425, ASh = 0.0520 + 0.0293,
                    CwStand = 0.4000 + 0.1600, CwSit = 0.1100,
                    SkinWbl0Lsm3 = 1.05,
                    Layers = new[]
                    {
                        new FialaLayerDef { Tissue = FialaTissue.Bone,      ROuter = 2.20 * M, Nodes = 1, Wbl0 = 0 },
                        new FialaLayerDef { Tissue = FialaTissue.Muscle,    ROuter = 4.80 * M, Nodes = 6, Wbl0 = 0.538 * LSM3 },
                        new FialaLayerDef { Tissue = FialaTissue.Fat,       ROuter = 5.33 * M, Nodes = 6, Wbl0 = 0.0036 * LSM3 },
                        new FialaLayerDef { Tissue = FialaTissue.SkinInner, ROuter = 5.53 * M, Nodes = 6, Wbl0 = 1.05 * LSM3 },
                    }
                },
                // Feet (both, L=48 cm): Bone r=2.00 N=1, Muscle r=2.50 N=2,
                // Fat r=3.26 N=4, Skin r=3.50 N=4. hx = 3.40 W/K.
                new FialaElement
                {
                    Name = "Feet", Sphere = false, Length = 48.0 * M, SectorFrac = 1.0,
                    RCore = 0, SurfaceArea = 0.106, Height = 0.10, Hx = 3.40,
                    ANat = 6.8, AFor = 210.0, AMix = -10.50,
                    ViewStand = (180.0 * 0.90 + 180.0 * 1.00) / 360.0,
                    ViewSit = (180.0 * 0.90 + 180.0 * 1.00) / 360.0,
                    ASk = 0.0750, ASw = 0.0350, ADl = 0.1010, ACs = 0.1850, ASh = 0.0020,
                    CwStand = 0.0500, CwSit = 0.0200,
                    SkinWbl0Lsm3 = 1.50,
                    Layers = new[]
                    {
                        new FialaLayerDef { Tissue = FialaTissue.Bone,      ROuter = 2.00 * M, Nodes = 1, Wbl0 = 0 },
                        new FialaLayerDef { Tissue = FialaTissue.Muscle,    ROuter = 2.50 * M, Nodes = 2, Wbl0 = 0.538 * LSM3 },
                        new FialaLayerDef { Tissue = FialaTissue.Fat,       ROuter = 3.26 * M, Nodes = 4, Wbl0 = 0.0036 * LSM3 },
                        new FialaLayerDef { Tissue = FialaTissue.SkinInner, ROuter = 3.50 * M, Nodes = 4, Wbl0 = 1.50 * LSM3 },
                    }
                },
            };

            foreach (var e in elements) e.Build();
            // Lung perfusion = basal cardiac output (4.9 L/min) distributed
            // over the lung node volume (Fiala 1999 Table 2, w_bl,0 = "CO").
            var thorax = elements.First(e => e.Name == "Thorax");
            double coM3s = 4.9e-3 / 60.0;
            var lung = thorax.Nodes.First(n => n.Tissue == FialaTissue.Lung);
            lung.Wbl0 = coM3s / lung.Volume;
            return elements.ToArray();
        }
    }

    #endregion

    #region Environment, clothing, solver

    /// <summary>Environment boundary data for one simulation run.</summary>
    internal sealed class FialaEnvironment
    {
        public double AirTemp;          // [degC]
        public double MRT;              // [degC]
        public double VapourPressurePa; // [Pa]
        public double Wind10m;          // [m/s] meteorological wind at 10 m (UTCI convention)
    }

    /// <summary>Subject / run configuration.</summary>
    internal sealed class FialaRunConfig
    {
        public double ActMet;           // [met] activity level (M/58.2)
        public double WalkSpeed;        // [m/s]
        public bool Sitting;
        public double IclM2KW;          // [m2K/W] uniform clothing insulation (<0: adaptive UTCI clothing)
        public double Im;               // [-] clothing vapour permeability index
        public double SexMetFactor;     // [-] multiplier on basal metabolism
        public double AgeAttenuation;   // [-] multiplier on sweat/shivering for age > 65
        public double BlpRelax;         // [-] blood pool relaxation
        public double DurationMin;      // [min]
        public double DtSec;            // [s]
    }

    /// <summary>Strain variables sampled at one exposure time.</summary>
    internal struct FialaSample
    {
        public double Rectal;       // [degC]
        public double Tskm;         // [degC] sensitivity-weighted mean skin temperature
        public double Face;         // [degC]
        public double SbfPct;       // [% of basal] total skin blood flow
        public double SweatGmin;    // [g/min] total sweat production rate
        public double WettedPct;    // [%] mean skin wettedness x 100
        public double ShiverW;      // [W]
    }

    internal sealed class FialaRunResult
    {
        public bool Failed;
        public double[][] Tfinal;
        public double TblpFinal;
        public double Tskm, THy, TRectal;
        public double SweatGmin, ShiverW, SbfLmin, Wetted;
        public double QConv, QRad, QEvap, QResp, QMet;
        public double LastDTskDtMin;    // [K/min] mean skin temperature rate at run end
        public double PosRateMemory;    // [K/min] decayed positive rate memory
        public FialaSample SampleEarly, SampleLate;
    }

    /// <summary>
    /// The Fiala multi-node thermoregulation solver. Thread-safe: all mutable
    /// state is per-run; anatomy and the neutral state are shared read-only.
    /// </summary>
    internal static class FialaModel
    {
        // Blood properties (Fiala 1999 Table 2)
        public const double BloodRho = 1069.0;      // [kg/m3]
        public const double BloodC = 3650.0;        // [J/kgK]
        public const double BloodRhoC = BloodRho * BloodC;
        public const double LambdaH2O = 2.43e6;     // [J/kg] heat of vaporisation at skin temperature
        public const double Sigma = 5.67051e-8;     // [W/m2K4]
        public const double EpsBody = 0.95;         // [-] body surface long-wave emissivity
        public const double MuBl = 0.932;           // [1/K] Stolwijk perfusion gain
        public const double ReOskInv = 0.003;       // [W/m2Pa] outer skin moisture permeability (ISO 7730)
        public const double SweatStoreMaxGM2 = 35.0;// [g/m2] max sweat accumulation (Jones & Ogawa 1992)
        public const double Mbas = 87.1;            // [W] whole-body basal metabolism (0.8 met)
        public const double ActBas = 0.8;           // [met] reclining basal activity
        public const double SweatMaxGmin = 23.0;    // [g/min]
        public const double ShiverMaxW = 350.0;     // [W]
        public const double CsMax = 600.0;          // [-]
        public const double DlMax = 500.0;          // [W/K]

        private static readonly Lazy<FialaElement[]> SharedAnatomy =
            new Lazy<FialaElement[]>(FialaAnatomy.Build, true);

        public static FialaElement[] Anatomy => SharedAnatomy.Value;

        // --------------------------------------------------------------------
        // Neutral state (thermoregulatory setpoints), computed once by solving
        // the steady-state passive system at the published thermo-neutral
        // condition (Fiala 1999 Table 3: 30 degC, Tsr = Ta, v = 0.05 m/s,
        // rh = 40%, nude, reclining 0.8 met, basal blood flow, no regulation).
        // --------------------------------------------------------------------
        internal sealed class NeutralState
        {
            public double TskmSet;     // [degC] sensitivity-weighted mean skin temperature
            public double THySet;      // [degC] hypothalamus (head innermost node)
            public double TRectalSet;  // [degC] abdomen core (viscera node)
            public double TblpSet;     // [degC] central blood pool
            public double SbfBasalM3s; // [m3/s] total basal skin blood flow
        }

        private static readonly Lazy<NeutralState> SharedNeutral =
            new Lazy<NeutralState>(ComputeNeutralState, true);

        public static NeutralState Neutral => SharedNeutral.Value;

        // Goff-Gratch saturation vapour pressure [hPa]
        public static double SatVP(double tC)
        {
            double T = 273.15 + tC;
            double lg =
                -7.90298 * (373.16 / T - 1.0)
                + 5.02808 * Math.Log10(373.16 / T)
                - 1.3816e-7 * (Math.Pow(10.0, 11.344 * (1.0 - T / 373.16)) - 1.0)
                + 8.1328e-3 * (Math.Pow(10.0, -3.49149 * (373.16 / T - 1.0)) - 1.0)
                + Math.Log10(1013.246);
            return Math.Pow(10.0, lg);
        }

        // Local air speed at body-element centre height via Oke (1987) log
        // profile (z0 = 0.01 m, reference height 10 m), UTCI convention.
        public static double LocalWind(double v10m, double height)
        {
            const double z0 = 0.01;
            double z = Math.Max(height, z0 * 1.5);
            return v10m * Math.Log(z / z0) / Math.Log(10.0 / z0);
        }

        // Wang (1990) mixed convection coefficient, Fiala 1999 Eq. 17.
        private static double HcMix(FialaElement e, double tbs, double ta, double var)
        {
            double inside = e.ANat * Math.Sqrt(Math.Abs(tbs - ta)) + e.AFor * var + e.AMix;
            return Math.Sqrt(Math.Max(inside, 1.0));
        }

        private static NeutralState ComputeNeutralState()
        {
            // Bootstrap setpoints (published Fiala values) for the calibration
            // run; the resulting state replaces them.
            var bootstrap = new NeutralState
            {
                TskmSet = 33.7,
                THySet = 36.8,
                TRectalSet = 36.9,
                TblpSet = 37.0,
                SbfBasalM3s = 0.0
            };
            var anatomy = FialaAnatomy.Build(); // private copy
            foreach (var e in anatomy)
                foreach (var nd in e.Nodes)
                    nd.T0 = 37.0; // initial guess

            var env = new FialaEnvironment
            {
                AirTemp = 30.0,
                MRT = 30.0,
                VapourPressurePa = 0.40 * SatVP(30.0) * 100.0,
                Wind10m = 0.05
            };
            var cfg = new FialaRunConfig
            {
                ActMet = ActBas,
                WalkSpeed = 0.0,
                Sitting = false,
                IclM2KW = 0.0, // nude
                Im = 0.38,
                SexMetFactor = 1.0,
                AgeAttenuation = 1.0,
                BlpRelax = 1.0,
                DurationMin = 240.0,
                DtSec = 60.0
            };
            var run = Run(anatomy, env, cfg, null, bootstrap, passiveOnly: true, initialT: null);
            if (run.Failed)
                throw new InvalidOperationException("Fiala neutral-state calibration failed.");

            var ns = new NeutralState
            {
                TskmSet = run.Tskm,
                THySet = run.THy,
                TRectalSet = run.TRectal,
                TblpSet = run.TblpFinal,
                SbfBasalM3s = anatomy.Sum(e => e.SkinWbl0Lsm3 * 1e-3 * e.VskinInner)
            };
            // Store per-node setpoints on the shared anatomy for run initialisation.
            var shared = Anatomy;
            for (int e = 0; e < shared.Length; e++)
                for (int i = 0; i < shared[e].Nodes.Length; i++)
                    shared[e].Nodes[i].T0 = run.Tfinal[e][i];
            return ns;
        }

        // --------------------------------------------------------------------
        // UTCI adaptive clothing model (Havenith et al. 2012), local intrinsic
        // insulation per body part [m2K/W] as a function of air temperature.
        // --------------------------------------------------------------------
        public static void AdaptiveClothing(double ta, double[] iclPerElement)
        {
            // Eq. (4): head (hat), with cold-protection weight w
            double wHead = 0.8 / (1.0 + Math.Exp(0.2 * ta + 6.0)) + 1.0;
            double iclHead = 0.17050 / (1.0 + Math.Exp(0.20430 * ta - 0.94440)) * wHead;
            // Eq. (5): torso incl. neck + upper arms
            double wTorso = 0.8 / (1.0 + Math.Exp(0.2 * ta + 4.0)) + 1.0;
            double iclTorso = (0.10000 / (1.0 + Math.Exp(0.40900 * ta - 8.34300))
                - 0.00135 * ta + 0.11240) * wTorso;
            // Eq. (6): lower arms
            double iclLArms = (0.16000 / (1.0 + Math.Exp(0.47370 * ta - 10.44580))
                - 0.00135 * ta + 0.05240) * wTorso;
            // Eq. (7): hands (gloves)
            double wHands = 0.3 / (1.0 + Math.Exp(0.2 * ta + 6.0)) + 1.0;
            double iclHands = 0.25110 / (1.0 + Math.Exp(0.21550 * ta - 0.01010)) * wHands;
            // Eq. (8): upper legs
            double iclULegs = 0.31620 / (1.0 + Math.Exp(0.18560 * ta - 1.64420)) + 0.10080;
            // Eq. (9): lower legs
            double iclLLegs = 0.31620 / (1.0 + Math.Exp(0.18560 * ta - 1.64420))
                + 0.10080 / (1.0 + Math.Exp(1.09740 * ta - 33.04490));
            // Eq. (10): feet (shoes)
            double iclFeet = 0.58130 / (1.0 + Math.Exp(0.09120 * ta + 0.60090)) + 0.03880;

            var anatomy = Anatomy;
            for (int e = 0; e < anatomy.Length; e++)
            {
                switch (anatomy[e].Name)
                {
                    case "Head": iclPerElement[e] = iclHead; break;
                    case "Face": iclPerElement[e] = 0.0; break;
                    case "Neck":
                    case "Shoulders":
                    case "Thorax":
                    case "Abdomen": iclPerElement[e] = iclTorso; break;
                    case "Arms":
                        iclPerElement[e] = (0.172 * iclTorso + 0.161 * iclLArms) / 0.333; break;
                    case "Hands": iclPerElement[e] = iclHands; break;
                    case "Legs":
                        iclPerElement[e] = (0.258 * iclULegs + 0.221 * iclLLegs) / 0.479; break;
                    case "Feet": iclPerElement[e] = iclFeet; break;
                }
                iclPerElement[e] = Math.Max(0.0, iclPerElement[e]);
            }
        }

        // Wind / walking corrections of clothing insulation and vapour
        // resistance (Havenith et al. 2012, ISO 9920 / ISO 11079 based).
        private static void ClothingCorrected(
            FialaElement[] anatomy, FialaEnvironment env, FialaRunConfig cfg,
            double[] iclOut, double[] reOut)
        {
            int nE = anatomy.Length;
            var icl = new double[nE];
            if (cfg.IclM2KW >= 0.0)
            {
                for (int e = 0; e < nE; e++)
                    icl[e] = anatomy[e].Name == "Face" ? 0.0 : cfg.IclM2KW;
            }
            else
            {
                AdaptiveClothing(env.AirTemp, icl);
            }

            double area = anatomy.Sum(e => e.SurfaceArea);
            double iclMean = 0;
            for (int e = 0; e < nE; e++) iclMean += icl[e] * anatomy[e].SurfaceArea;
            iclMean /= area;
            double fcl = 1.0 + 1.81 * iclMean;
            const double IaStatic = 0.0853; // [m2K/W]
            double iT = iclMean + IaStatic / fcl;

            double vw = Math.Min(Math.Max(cfg.WalkSpeed, 0.0), 1.2);
            double varMean = 0;
            for (int e = 0; e < nE; e++)
            {
                double va = LocalWind(env.Wind10m, anatomy[e].Height);
                varMean += Math.Sqrt(vw * vw + va * va) * anatomy[e].SurfaceArea;
            }
            varMean /= area;

            // CORR I_T (Havenith et al. 2012)
            double varC = Math.Min(Math.Max(varMean, 0.4), 18.0);
            double corrIT = Math.Exp(-0.0512 * (varC - 0.4)
                + 0.794e-3 * (varC - 0.4) * (varC - 0.4) - 0.0639 * vw);
            double iTr = iT * corrIT;
            double iaR = IaStatic * (0.92 * Math.Exp(-0.15 * varC - 0.22 * vw) - 0.0045);
            double corrIcl = ((iTr - iaR) / fcl) / (2.5 * 0.155);
            corrIcl = Math.Max(0.0, Math.Min(1.5, corrIcl));

            // Vapour resistance correction (ISO 9920, Havenith et al. 1999/2002)
            double varE = Math.Min(Math.Max(varMean, 0.15), 3.5);
            double corrRe = Math.Exp(-0.468 * (varE - 0.15)
                + 0.080 * (varE - 0.15) * (varE - 0.15)
                - 0.874 * vw + 0.358 * vw * vw);

            for (int e = 0; e < nE; e++)
            {
                iclOut[e] = icl[e] * corrIcl;
                reOut[e] = 0.06 * icl[e] / Math.Max(cfg.Im, 0.05) * corrRe * 1000.0; // -> [m2Pa/W]
            }
        }

        // --------------------------------------------------------------------
        // Core transient solver.
        // Crank-Nicholson (theta = 0.5) finite-volume discretisation of the
        // Pennes bioheat equation per body element, coupled through the central
        // blood pool with counter-current heat exchange (Fiala 1999 Eq. 10),
        // Fiala 2001/2012 active system, evaporation model with sweat
        // accumulation (Jones & Ogawa 1992), Fanger respiratory heat loss
        // distributed over face / neck / lung (Fiala 2012).
        // --------------------------------------------------------------------
        public static FialaRunResult Run(
            FialaElement[] anatomyShared, FialaEnvironment env, FialaRunConfig cfg,
            double[] sampleTimesMin, NeutralState neutral,
            bool passiveOnly = false, double[][] initialT = null)
        {
            var res = new FialaRunResult();
            // Deep-copy the anatomy: nodes/elements carry per-run runtime state
            // (QmCur, BetaCur, evaporation state) and the solver is called
            // concurrently (Parallel.For). Static geometry and setpoints are
            // copied; the shared instance stays read-only.
            var anatomy = CloneAnatomy(anatomyShared);
            int nE = anatomy.Length;

            // Clothing (corrected for wind/walking)
            var icl = new double[nE];
            var reCl = new double[nE];
            ClothingCorrected(anatomy, env, cfg, icl, reCl);
            double areaAll = anatomy.Sum(e => e.SurfaceArea);
            double iclMean = 0;
            for (int e = 0; e < nE; e++) iclMean += icl[e] * anatomy[e].SurfaceArea;
            iclMean /= areaAll;
            double fcl = 1.0 + 1.81 * iclMean;

            // Relative wind per element (local air speed + walking, direction-averaged)
            double vw = Math.Min(Math.Max(cfg.WalkSpeed, 0.0), 1.2);
            var varE = new double[nE];
            for (int e = 0; e < nE; e++)
            {
                double va = LocalWind(env.Wind10m, anatomy[e].Height);
                varE[e] = Math.Sqrt(vw * vw + va * va);
            }

            // Internal workload H [W] (Fiala 1999 Eq. 6-7)
            double act = cfg.ActMet;
            double eta = act > 1.6 ? Math.Min(0.2, Math.Max(0.0, 0.2 * Math.Tanh(0.39 * act - 0.60))) : 0.0;
            double Hwork = Math.Max(0.0, act * Mbas / ActBas * (1.0 - eta) - Mbas);

            // Temperature state
            var T = new double[nE][];
            for (int e = 0; e < nE; e++)
            {
                T[e] = new double[anatomy[e].Nodes.Length];
                for (int i = 0; i < T[e].Length; i++)
                {
                    double t0 = initialT != null ? initialT[e][i] : anatomy[e].Nodes[i].T0;
                    T[e][i] = t0 > 0 ? t0 : 37.0;
                }
            }
            double tblp = neutral.TblpSet;

            var sweatStore = new double[nE]; // [kg] stored sweat at the surface
            var betaSkin = new double[nE];   // [W/K] actual skin blood flow
            for (int e = 0; e < nE; e++) betaSkin[e] = anatomy[e].Beta0SkinWK;

            double shW = 0, cs = 0, dl = 0, swGmin = 0, resp = 0, qMet = 0;
            double tskmPrev = neutral.TskmSet;
            double posRateMax = 0.0, posRateTimeMin = 1e9, lastRate = 0.0;

            double dt = cfg.DtSec;
            int nSteps = Math.Max(1, (int)Math.Round(cfg.DurationMin * 60.0 / dt));
            double[] sampleT = sampleTimesMin ?? new double[0];
            var samples = new List<FialaSample>();

            var tbla = new double[nE];
            for (int e = 0; e < nE; e++) tbla[e] = tblp;

            double qConv = 0, qRad = 0, qEvap = 0;

            for (int step = 1; step <= nSteps; step++)
            {
                double tMin = step * dt / 60.0;

                // Two outer iterations per step (active system + blood + BC).
                for (int iter = 0; iter < 2; iter++)
                {
                    // ---- Active system (Fiala 2001/2012 control equations) ----
                    double tskm = 0, aSkSum = 0;
                    for (int e = 0; e < nE; e++)
                    {
                        tskm += anatomy[e].ASk * T[e][anatomy[e].Nodes.Length - 1];
                        aSkSum += anatomy[e].ASk;
                    }
                    tskm /= aSkSum;
                    double tHy = T[0][0];
                    double dTskm = tskm - neutral.TskmSet;
                    double dThy = tHy - neutral.THySet;
                    double rateMin = (tskm - tskmPrev) / (dt / 60.0); // [K/min]
                    double rateNeg = Math.Min(0.0, rateMin);

                    if (!passiveOnly)
                    {
                        shW = 10.0 * (Math.Tanh(0.48 * dTskm + 3.62) - 1.0) * dTskm
                            - 27.9 * dThy + 1.7 * dTskm * rateNeg - 28.6;
                        shW = Math.Max(0.0, Math.Min(ShiverMaxW, shW));
                        shW = Math.Max(0.0, shW - Hwork); // exercise compensation

                        cs = 35.0 * (Math.Tanh(0.34 * dTskm + 1.07) - 1.0) * dTskm
                            + 3.9 * dTskm * rateNeg;
                        cs = Math.Max(0.0, Math.Min(CsMax, cs));

                        dl = 21.0 * (Math.Tanh(0.79 * dTskm - 0.70) + 1.0) * dTskm
                            + 32.0 * (Math.Tanh(3.29 * dThy - 1.46) + 1.0) * dThy;
                        dl = Math.Max(0.0, Math.Min(DlMax, dl));

                        swGmin = (0.8 * Math.Tanh(0.59 * dTskm - 0.19) + 1.2) * dTskm
                            + (5.7 * Math.Tanh(1.98 * dThy - 1.03) + 6.3) * dThy;
                        swGmin = Math.Max(0.0, Math.Min(SweatMaxGmin, swGmin));
                        if (cfg.AgeAttenuation < 1.0)
                        {
                            swGmin *= cfg.AgeAttenuation;
                            shW *= cfg.AgeAttenuation;
                        }
                    }

                    // ---- Local skin blood flow (Fiala 2012, beta_i) ----
                    for (int e = 0; e < nE; e++)
                    {
                        var el = anatomy[e];
                        double tskI = T[e][el.Nodes.Length - 1];
                        double q10 = Math.Pow(2.0, Math.Max(-3.0, Math.Min(3.0,
                            (tskI - el.Nodes[el.Nodes.Length - 1].T0) / 10.0)));
                        if (passiveOnly)
                        {
                            betaSkin[e] = el.Beta0SkinWK * q10;
                        }
                        else
                        {
                            double num = el.Beta0SkinWK + el.ADl * dl;
                            double den = 1.0 + el.ACs * cs * Math.Exp(-dl / 80.0);
                            betaSkin[e] = num / den * q10;
                        }
                    }

                    // ---- Metabolic sources and perfusion per node ----
                    double qMetTotal = 0;
                    for (int e = 0; e < nE; e++)
                    {
                        var el = anatomy[e];
                        double cw = cfg.Sitting ? el.CwSit : el.CwStand;
                        for (int i = 0; i < el.Nodes.Length; i++)
                        {
                            var nd = el.Nodes[i];
                            double qm = nd.Qm0 * cfg.SexMetFactor;
                            double dq = 0;
                            if (nd.Qm0 > 0)
                            {
                                // Q10 local autonomic regulation (Fiala 1999 Eq. 4)
                                dq += nd.Qm0 * cfg.SexMetFactor *
                                    (Math.Pow(2.0, Math.Max(-3.0, Math.Min(3.0,
                                        (T[e][i] - nd.T0) / 10.0))) - 1.0);
                            }
                            if (nd.Tissue == FialaTissue.Muscle && el.Vmus > 1e-12)
                                dq += (cw * Hwork + el.ASh * shW) / el.Vmus;
                            qm += dq;
                            nd.QmCur = qm;
                            qMetTotal += qm * nd.Volume;
                            if (nd.Tissue == FialaTissue.SkinInner)
                            {
                                nd.BetaCur = el.VskinInner > 1e-12 && nd.Volume > 1e-18
                                    ? betaSkin[e] / el.VskinInner
                                    : 0.0;
                            }
                            else if (nd.Tissue == FialaTissue.Lung)
                            {
                                nd.BetaCur = BloodRhoC * nd.Wbl0;
                            }
                            else if (nd.Wbl0 > 0)
                            {
                                nd.BetaCur = BloodRhoC * nd.Wbl0 + MuBl * dq;
                            }
                            else
                            {
                                nd.BetaCur = 0.0;
                            }
                            if (nd.BetaCur < 0) nd.BetaCur = 0;
                        }
                    }
                    qMet = qMetTotal;

                    // ---- Respiratory heat loss (Fanger form, Fiala 2012) ----
                    double pa = env.VapourPressurePa;
                    double ta = env.AirTemp;
                    resp = 3.233 * qMetTotal * (0.0277 - 6.5e-5 * ta - 4.91e-6 * pa)
                        + 1.44e-3 * qMetTotal * (32.6 - 0.934 * ta + 1.96e-4 * pa);
                    resp = Math.Max(0.0, resp);

                    // ---- Blood circulation: arterial temperatures and pool ----
                    for (int inner = 0; inner < 2; inner++)
                    {
                        double sumC = 0, sumCT = 0;
                        for (int e = 0; e < nE; e++)
                        {
                            var el = anatomy[e];
                            double ci = 0, ct = 0;
                            for (int i = 0; i < el.Nodes.Length; i++)
                            {
                                var nd = el.Nodes[i];
                                double b = nd.BetaCur * nd.Volume;
                                ci += b;
                                ct += b * T[e][i];
                            }
                            if (ci > 1e-12)
                            {
                                double tblv = ct / ci;
                                // Fiala 1999 Eq. 10 (counter-current heat exchange)
                                tbla[e] = (ci * tblp + el.Hx * tblv) / (ci + el.Hx);
                                double tblvx = tblv + (tblp - tbla[e]);
                                sumC += ci;
                                sumCT += ci * tblvx;
                            }
                            else
                            {
                                tbla[e] = tblp;
                            }
                        }
                        if (sumC > 1e-12)
                        {
                            double tNew = sumCT / sumC;
                            tblp = cfg.BlpRelax * tNew + (1.0 - cfg.BlpRelax) * tblp;
                        }
                    }

                    // ---- Boundary conditions and solve per element ----
                    qConv = 0; qRad = 0; qEvap = 0;
                    double theta = dt <= 120.0 ? 0.5 : 1.0; // Crank-Nicholson
                    for (int e = 0; e < nE; e++)
                    {
                        var el = anatomy[e];
                        int n = el.Nodes.Length;
                        double tbs = T[e][n - 1];
                        double hc = HcMix(el, tbs, env.AirTemp, varE[e]);
                        double tbsK = tbs + 273.15;
                        double tmrtK = env.MRT + 273.15;
                        double hr = Sigma * EpsBody * (cfg.Sitting ? el.ViewSit : el.ViewStand)
                            * (tbsK * tbsK + tmrtK * tmrtK) * (tbsK + tmrtK);
                        double hSum = hc + hr;
                        double uDry = 1.0 / (icl[e] + 1.0 / Math.Max(fcl * hSum, 1e-6));
                        double tEnv = (hc * env.AirTemp + hr * env.MRT) / hSum;

                        // ---- Evaporation (Fiala 2012 Eq. 9 + sweat storage) ----
                        double tskI = tbs;
                        double q10sw = Math.Pow(2.0, Math.Max(-3.0, Math.Min(3.0,
                            (tskI - el.Nodes[n - 1].T0) / 10.0)));
                        double swLocalKgS = passiveOnly ? 0.0
                            : el.ASw * swGmin * q10sw * 1e-3 / 60.0; // [kg/s]
                        el.SweatProdKgS = swLocalKgS;

                        int iOsk = Math.Max(el.FirstOuterSkin - 1, 0);
                        double pOskSat = SatVP(T[e][iOsk]) * 100.0; // [Pa]
                        double pSkSat = SatVP(tbs) * 100.0;
                        double eAvail = LambdaH2O * (swLocalKgS + sweatStore[e] / dt) / el.SurfaceArea;
                        // Total evaporative resistance: clothing plus the boundary
                        // air layer (Havenith et al. 2012 Eq. 22-23:
                        // R_eT = R_e,cl + R_e,a/f_cl with R_e,a = 0.06/h_c [m2kPa/W]).
                        // Without the air layer the nude case would be free evaporation.
                        double re = reCl[e] + 0.06 / Math.Max(hc, 0.5) * 1000.0 / fcl; // [m2Pa/W]
                        double reOsk = 1.0 / ReOskInv;
                        double rTot = 1.0 / reOsk + 1.0 / re;
                        double pSk = (eAvail + pOskSat / reOsk + env.VapourPressurePa / re) / rTot;
                        if (pSk > pSkSat) pSk = pSkSat;
                        double eEvap = Math.Max(0.0, (pSk - env.VapourPressurePa) / re); // [W/m2]
                        el.EvapCur = eEvap;
                        el.PskCur = pSk;
                        el.PskSatCur = pSkSat;
                        el.ReCur = re;
                        el.PaCur = env.VapourPressurePa;

                        // ---- CN-FV solve (Thomas algorithm) ----
                        var a = new double[n];
                        var b = new double[n];
                        var c = new double[n];
                        var d = new double[n];
                        for (int i = 0; i < n; i++)
                        {
                            var nd = el.Nodes[i];
                            double gm = el.Cond[i];
                            double gp = i < n - 1 ? el.Cond[i + 1] : 0.0;
                            double blood = nd.BetaCur * nd.Volume;
                            double hEnv = i == n - 1 ? uDry * el.SurfaceArea : 0.0;
                            b[i] = nd.Cap / dt + theta * (gm + gp) + blood + hEnv;
                            a[i] = -theta * gm;
                            c[i] = -theta * gp;
                            double rhs = nd.Cap / dt * T[e][i];
                            if (i > 0) rhs += (1.0 - theta) * gm * (T[e][i - 1] - T[e][i]);
                            if (i < n - 1) rhs += (1.0 - theta) * gp * (T[e][i + 1] - T[e][i]);
                            rhs += blood * tbla[e];
                            rhs += nd.QmCur * nd.Volume;
                            if (i == n - 1)
                            {
                                rhs += hEnv * tEnv;
                                rhs -= eEvap * el.SurfaceArea;
                                // Respiration: 25% each on face and neck surfaces
                                if (el.Name == "Face" || el.Name == "Neck")
                                    rhs -= 0.25 * resp;
                            }
                            // Respiration: 50% volumetric in the lung node
                            if (nd.Tissue == FialaTissue.Lung)
                                rhs -= 0.5 * resp;
                            d[i] = rhs;
                        }
                        SolveTdma(a, b, c, d, T[e], n);

                        if (iter == 1)
                        {
                            double qdry = uDry * (T[e][n - 1] - tEnv) * el.SurfaceArea;
                            qConv += hc / hSum * qdry;
                            qRad += hr / hSum * qdry;
                            qEvap += eEvap * el.SurfaceArea;
                        }
                    }

                    // NaN / runaway guard
                    for (int e = 0; e < nE; e++)
                        for (int i = 0; i < T[e].Length; i++)
                        {
                            if (double.IsNaN(T[e][i]) || double.IsInfinity(T[e][i]))
                            {
                                res.Failed = true;
                                return res;
                            }
                            T[e][i] = Math.Max(-20.0, Math.Min(65.0, T[e][i]));
                        }
                }

                // ---- End-of-step updates ----
                // Sweat storage (Jones & Ogawa 1992, max 35 g/m2)
                for (int e = 0; e < nE; e++)
                {
                    var el = anatomy[e];
                    int iOsk = Math.Max(el.FirstOuterSkin - 1, 0);
                    double pOskSat = SatVP(T[e][iOsk]) * 100.0;
                    double eDiff = (pOskSat - el.PskCur) * ReOskInv; // [W/m2]
                    double eSweat = Math.Max(0.0, el.EvapCur - eDiff);
                    double evapKgS = eSweat * el.SurfaceArea / LambdaH2O;
                    sweatStore[e] += (el.SweatProdKgS - evapKgS) * dt;
                    double maxStore = SweatStoreMaxGM2 * 1e-3 * el.SurfaceArea;
                    if (sweatStore[e] < 0) sweatStore[e] = 0;
                    if (sweatStore[e] > maxStore) sweatStore[e] = maxStore; // drip-off
                }

                // dTsk/dt and positive-rate memory (DTS)
                double tskmNow = 0, aSkSum2 = 0;
                for (int e = 0; e < nE; e++)
                {
                    tskmNow += anatomy[e].ASk * T[e][anatomy[e].Nodes.Length - 1];
                    aSkSum2 += anatomy[e].ASk;
                }
                tskmNow /= aSkSum2;
                double rate = (tskmNow - tskmPrev) / (dt / 60.0); // [K/min]
                lastRate = rate;
                posRateTimeMin += dt / 60.0;
                double mem = posRateMax * Math.Exp(-0.681 * posRateTimeMin);
                if (rate > 0 && rate > mem)
                {
                    posRateMax = rate;
                    posRateTimeMin = 0.0;
                }
                tskmPrev = tskmNow;

                // Sampling
                while (samples.Count < sampleT.Length && sampleT[samples.Count] <= tMin + 1e-9)
                    samples.Add(CaptureSample(anatomy, T, betaSkin, swGmin, shW, neutral, areaAll));
            }

            // ---- Final outputs ----
            res.Tfinal = T;
            res.TblpFinal = tblp;
            double tskmF = 0, aSkF = 0;
            for (int e = 0; e < nE; e++)
            {
                tskmF += anatomy[e].ASk * T[e][anatomy[e].Nodes.Length - 1];
                aSkF += anatomy[e].ASk;
            }
            res.Tskm = tskmF / aSkF;
            res.THy = T[0][0];
            res.TRectal = T[5][0]; // abdomen core (viscera)
            res.SweatGmin = swGmin;
            res.ShiverW = shW;
            res.SbfLmin = betaSkin.Sum() / BloodRhoC * 1000.0 * 60.0;
            res.QConv = qConv;
            res.QRad = qRad;
            res.QEvap = qEvap;
            res.QResp = resp;
            res.QMet = qMet;
            double wSum = 0;
            for (int e = 0; e < nE; e++)
            {
                var el = anatomy[e];
                double eMax = (el.PskSatCur - el.PaCur) / Math.Max(el.ReCur, 1.0);
                double w = eMax > 1e-9 ? Math.Max(0.0, Math.Min(1.0, el.EvapCur / eMax)) : 0.0;
                wSum += w * el.SurfaceArea;
            }
            res.Wetted = wSum / areaAll;
            res.LastDTskDtMin = lastRate;
            res.PosRateMemory = posRateMax * Math.Exp(-0.681 * posRateTimeMin);
            if (samples.Count >= 1) res.SampleEarly = samples[0];
            if (samples.Count >= 2) res.SampleLate = samples[1];
            else if (samples.Count == 1) res.SampleLate = samples[0];
            return res;
        }

        private static FialaSample CaptureSample(
            FialaElement[] anatomy, double[][] T, double[] betaSkin,
            double swGmin, double shW, NeutralState neutral, double areaAll)
        {
            int nE = anatomy.Length;
            var s = new FialaSample();
            double tskm = 0, aSk = 0, wSum = 0;
            for (int e = 0; e < nE; e++)
            {
                var el = anatomy[e];
                tskm += el.ASk * T[e][el.Nodes.Length - 1];
                aSk += el.ASk;
                double eMax = (el.PskSatCur - el.PaCur) / Math.Max(el.ReCur, 1.0);
                double w = eMax > 1e-9 ? Math.Max(0.0, Math.Min(1.0, el.EvapCur / eMax)) : 0.0;
                wSum += w * el.SurfaceArea;
            }
            s.Tskm = tskm / aSk;
            s.Rectal = T[5][0];
            s.Face = T[1][anatomy[1].Nodes.Length - 1];
            s.SbfPct = neutral.SbfBasalM3s > 1e-12
                ? betaSkin.Sum() / BloodRhoC / neutral.SbfBasalM3s * 100.0 : 100.0;
            s.SweatGmin = swGmin;
            s.ShiverW = shW;
            s.WettedPct = wSum / areaAll * 100.0;
            return s;
        }

        // Deep copy of the anatomy so that per-run runtime state never touches
        // the shared read-only instance.
        private static FialaElement[] CloneAnatomy(FialaElement[] src)
        {
            var dst = new FialaElement[src.Length];
            for (int e = 0; e < src.Length; e++)
            {
                var s = src[e];
                var el = new FialaElement
                {
                    Name = s.Name,
                    Sphere = s.Sphere,
                    Length = s.Length,
                    SectorFrac = s.SectorFrac,
                    RCore = s.RCore,
                    SurfaceArea = s.SurfaceArea,
                    Height = s.Height,
                    Hx = s.Hx,
                    ANat = s.ANat,
                    AFor = s.AFor,
                    AMix = s.AMix,
                    ViewStand = s.ViewStand,
                    ViewSit = s.ViewSit,
                    ASk = s.ASk,
                    ASw = s.ASw,
                    ADl = s.ADl,
                    ACs = s.ACs,
                    ASh = s.ASh,
                    CwStand = s.CwStand,
                    CwSit = s.CwSit,
                    SkinWbl0Lsm3 = s.SkinWbl0Lsm3,
                    Layers = s.Layers,
                    R = s.R,
                    Vmus = s.Vmus,
                    VskinInner = s.VskinInner,
                    Beta0SkinWK = s.Beta0SkinWK,
                    FirstOuterSkin = s.FirstOuterSkin,
                    Cond = (double[])s.Cond.Clone()
                };
                el.Nodes = new FialaNode[s.Nodes.Length];
                for (int i = 0; i < s.Nodes.Length; i++)
                {
                    var sn = s.Nodes[i];
                    el.Nodes[i] = new FialaNode
                    {
                        Tissue = sn.Tissue,
                        R = sn.R,
                        Volume = sn.Volume,
                        K = sn.K,
                        Rho = sn.Rho,
                        C = sn.C,
                        Qm0 = sn.Qm0,
                        Wbl0 = sn.Wbl0,
                        Cap = sn.Cap,
                        T0 = sn.T0
                    };
                }
                dst[e] = el;
            }
            return dst;
        }

        private static void SolveTdma(double[] a, double[] b, double[] c, double[] d, double[] x, int n)
        {
            for (int i = 1; i < n; i++)
            {
                double w = a[i] / b[i - 1];
                b[i] -= w * c[i - 1];
                d[i] -= w * d[i - 1];
            }
            x[n - 1] = d[n - 1] / b[n - 1];
            for (int i = n - 2; i >= 0; i--)
                x[i] = (d[i] - c[i] * x[i + 1]) / b[i];
        }
    }

    #endregion
}
