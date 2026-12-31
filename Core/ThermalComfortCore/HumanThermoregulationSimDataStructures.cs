using System;
using System.Collections.Generic;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Types;

namespace ThermalComfort.Core
{
    // ========================================================================
    // UTCI-like / Custom Fiala Multi-Node Data Structures
    // Reference: Fiala, D. (1998). Dynamic Simulation of Human Heat Transfer
    //   and Thermal Comfort. PhD Thesis, De Montfort University.
    //   + Fiala et al. (2012), Int J Biometeorol 56:419-431
    // ========================================================================

    /// <summary>
    /// Body segment types in the Fiala multi-segment model.
    /// 12 segments total (excluding face/shoulders sub-elements for simplicity).
    /// Ref: Fiala (1998) Chap.3.2, Table A.1
    /// </summary>
    public enum BodySegment
    {
        Head = 0,      // Spherical - brain
        Neck = 1,      // Cylindrical
        Shoulders = 2, // Cylindrical
        Arms = 3,      // Cylindrical - left & right combined
        Hands = 4,     // Cylindrical
        Thorax = 5,    // Cylindrical
        Abdomen = 6,   // Cylindrical
        Legs = 7,      // Cylindrical - left & right combined
        Feet = 8,      // Cylindrical
        Face = 9,      // Spherical - frontal
        Forehead = 10, // Spherical
        Pelvis = 11    // Cylindrical
    }

    /// <summary>
    /// Tissue layer types. Seven tissue materials per Fiala (1998) Table A.1.
    /// </summary>
    public enum TissueLayer
    {
        Brain = 0,
        Lung = 1,
        Bone = 2,
        Muscle = 3,
        Viscera = 4,
        Fat = 5,
        InnerSkin = 6,
        OuterSkin = 7
    }

    /// <summary>
    /// Radial node within a body segment sector.
    /// Stores temperature and references to tissue properties.
    /// </summary>
    public class BodyNode
    {
        public double Temperature { get; set; }    // Node temperature [degC]
        public double Radius { get; set; }         // Radial position [m]
        public TissueLayer Tissue { get; set; }    // Tissue type
        public double Area { get; set; }           // Node annular surface area [m2]
        public double Volume { get; set; }         // Node volume [m3]

        // Thermal properties (from tissue table)
        public double Conductivity { get; set; }   // k [W/(m*K)]
        public double Density { get; set; }        // rho [kg/m3]
        public double SpecificHeat { get; set; }   // c [J/(kg*K)]
        public double MetabolicRate { get; set; }  // q_m [W/m3] - basal
        public double BloodFlow { get; set; }      // w_bl [s^-1] - basal perfusion

        // Coefficients for TDMA (implicit Euler / transient)
        public double Alpha { get; set; }          // Left coefficient (r-1 coupling)
        public double Beta { get; set; }           // Center coefficient
        public double Gamma { get; set; }          // Right coefficient (r+1 coupling)
        public double Source { get; set; }         // RHS source term [W]

        public BodyNode() { Temperature = 37.0; }
    }

    /// <summary>
    /// Body segment definition containing node arrays and geometry.
    /// Ref: Fiala (1998) Table A.1 for geometry parameters.
    /// </summary>
    public class BodySegmentModel
    {
        public BodySegment Segment { get; set; }
        public bool IsSphere { get; set; }         // true=head/face, false=cylinder
        public double TotalRadius { get; set; }    // Outer radius [m]
        public double CoreRadius { get; set; }     // Isothermal core radius [m]
        public double SurfaceArea { get; set; }    // Skin surface area [m2]
        public double SectorAngle { get; set; }    // Angular sector [rad]

        // Nodes: array of radial nodes from core to skin
        public BodyNode[] Nodes { get; set; }
        public int NumNodes => Nodes?.Length ?? 0;

        // Active system outputs per segment
        public double SkinBloodFlow { get; set; }  // Local SBF [m3/s]
        public double ShiveringRate { get; set; }  // Local shivering [W/m3]
        public double SweatRate { get; set; }      // Local sweat [g/min]

        // Convection parameters (from Fiala Table A.1)
        public double A_nat { get; set; }          // Natural conv. coefficient
        public double A_frc { get; set; }          // Forced conv. coefficient
        public double A_mix { get; set; }          // Mixed conv. coefficient

        // View factor to environment
        public double ViewFactor { get; set; }

        public BodySegmentModel() { }
    }

    /// <summary>
    /// Central blood pool model.
    /// Ref: Fiala (1998) Eq.3.50 - couples all body segments.
    /// </summary>
    public class BloodPool
    {
        public double Temperature { get; set; }    // T_blp [degC]
        public double Density { get; set; }        // 1050 kg/m3
        public double SpecificHeat { get; set; }   // 3850 J/(kg*K)
        public double Volume { get; set; }         // ~5.0 L

        // Counter-current heat exchange coefficients per segment
        public Dictionary<BodySegment, double> CCX_Coefficients { get; set; }

        public BloodPool()
        {
            Temperature = 37.0;
            Density = 1050.0;
            SpecificHeat = 3850.0;
            Volume = 5.0e-3; // m3
            CCX_Coefficients = new Dictionary<BodySegment, double>();
        }
    }

    // ========================================================================
    // UTCI Structured Data Containers (for Grasshopper wire connections)
    // ========================================================================
    // NOTE: The thermoregulation model is implemented in FialaModel.cs
    // (passive/active systems per Fiala 1999/2001/2012) and the equivalent
    // temperature procedure in FialaEqT.cs (Bröde et al. 2012).

    /// <summary>
    /// Structured weather/environmental data for UTCI simulation.
    /// Clothing parameters moved to UtciHumanSet (AutoClo / CloValue fields).
    /// </summary>
    public class UtciWeatherSet
    {
        public double AirTemp { get; set; }        // T_a [degC]
        public double RH { get; set; }             // Relative humidity [%]
        public double WindSpeed { get; set; }      // v_a [m/s] at 1.5m pedestrian height
        public double MRT { get; set; }            // Mean radiant temperature [degC]
        public double VapourPressure { get; set; } // e [hPa] - actual water vapour pressure
        public double AtmosphericPressure { get; set; } // p [hPa]
    }

    /// <summary>
    /// Simulation base settings for the UTCI-Fiala multi-node thermoregulation
    /// simulator. Reference environment (EqT baseline per Bröde et al. 2012),
    /// physiology coefficients, and transient control. Defaults use the UTCI
    /// reference parameters (M=135 W/m2, v=0.5 m/s at 10 m, RH=50% capped at
    /// 20 hPa, exposure duration 120 min, BlpRelax=0.85).
    /// </summary>
    public class SimulationSettings
    {
        // --- Reference environment (defines the EqT baseline, Bröde et al. 2012) ---
        public double RefMetRate { get; set; }     // M_ref [W/m2]  UTCI-like default: 135
        public double RefWindSpeed { get; set; }   // v_ref [m/s]   UTCI-like default: 0.5
        public double RefRH { get; set; }          // RH_ref [%]    Default: 50

        // --- Physiology coefficients ---
        public double AgeAttenuation { get; set; } // >65 response attenuation factor
        public double SexMetFactor { get; set; }   // Female basal M relative to male (ISO:0.90)

        // --- Transient control ---
        public double TransientDurationMinutes { get; set; } // Exposure duration [min] (default: 120, UTCI)
        public double TransientTimeStep { get; set; }        // Time step for transient simulation [s] (default: 60)
        public double BlpRelax { get; set; }       // Blood pool relaxation factor [0.1..1.0] for transient solver (default: 0.85)
    }

    /// <summary>
    /// Structured human/activity data for UTCI simulation.
    /// </summary>
    public class UtciHumanSet
    {
        public double MetRate { get; set; }        // M [W/m2] - metabolic heat production
        public bool AutoMet { get; set; }          // Auto-calculate from WalkSpeed
        public double WalkSpeed { get; set; }      // v_walk [m/s]
        public int Posture { get; set; }           // 0 = standing, 1 = sitting
        public bool AutoClo { get; set; }          // Auto clothing insulation
        public double CloValue { get; set; }       // I_cl [clo] (if AutoClo=false)
        public double BodyWeight { get; set; }     // [kg] - default 73.5 (Fiala reference man)
        public double BodyHeight { get; set; }     // [m] - default 1.75
        public double Age { get; set; }            // [years] - for UTCI age correction
        public int Sex { get; set; }               // 0 = male, 1 = female
    }

    /// <summary>
    /// Complete simulation results from the custom Fiala multi-node EqT (UTCI-like) model.
    /// </summary>
    public class UtciResultSet
    {
        // --- Primary outputs ---
        public double EquivalentTemperature { get; set; }  // Custom Fiala multi-node EqT (UTCI-like) [degC]
        public double DTS { get; set; }            // Dynamic Thermal Sensation [-3 to +3] (Fiala model)

        // --- Body temperatures ---
        public double MeanSkinTemp { get; set; }   // Area-weighted mean skin [degC]
        public double CoreTemp { get; set; }       // Brain/hypothalamus [degC]
        public double OralTemp { get; set; }       // Simulated oral [degC]
        public double RectalTemp { get; set; }     // Simulated rectal [degC]

        // --- Transient dynamic states for DTS ---
        public double LastDTskDt { get; set; }     // dTsk/dt at end of transient run [K/s]
        public double TauPosMemory { get; set; }   // Decayed positive dTsk/dt memory [K/s]

        // --- Regulatory responses ---
        public double SweatRate { get; set; }      // Total [g/min]
        public double Shivering { get; set; }      // Total [W]
        public double SkinBloodFlow { get; set; }  // Total [L/min]
        public double SkinWettedness { get; set; } // [-]

        // --- Heat balance components ---
        public double Q_convection { get; set; }   // [W]
        public double Q_radiation { get; set; }    // [W]
        public double Q_evaporation { get; set; }  // [W]
        public double Q_respiration { get; set; }  // [W]
        public double Q_metabolism { get; set; }   // [W]
        public double Q_storage { get; set; }      // [W]

        }

    // ========================================================================
    // Grasshopper Goo wrappers for structured data types
    // ========================================================================

    public class GH_UtciWeatherSet : GH_Goo<UtciWeatherSet>
    {
        public GH_UtciWeatherSet() : base(new UtciWeatherSet()) { }
        public GH_UtciWeatherSet(UtciWeatherSet ws) : base(ws) { }

        public override bool IsValid => Value != null;
        public override string IsValidWhyNot => IsValid ? "" : "Invalid UTCI Weather Set";
        public override string TypeName => "UTCI Weather Set";
        public override string TypeDescription => "Structured weather/environmental data for UTCI";

        public override IGH_Goo Duplicate()
        {
            if (Value == null) return new GH_UtciWeatherSet();
            return new GH_UtciWeatherSet(new UtciWeatherSet
            {
                AirTemp = Value.AirTemp,
                RH = Value.RH,
                WindSpeed = Value.WindSpeed,
                MRT = Value.MRT,
                VapourPressure = Value.VapourPressure,
                AtmosphericPressure = Value.AtmosphericPressure
            });
        }

        public override string ToString()
        {
            if (Value == null) return "Null UTCI Weather Set";
            return $"UTCI Weather [Ta={Value.AirTemp:F1}C, RH={Value.RH:F0}%, " +
                   $"Va={Value.WindSpeed:F1}m/s, MRT={Value.MRT:F1}C]";
        }
    }

    public class GH_UtciHumanSet : GH_Goo<UtciHumanSet>
    {
        public GH_UtciHumanSet() : base(new UtciHumanSet()) { }
        public GH_UtciHumanSet(UtciHumanSet hs) : base(hs) { }

        public override bool IsValid => Value != null;
        public override string IsValidWhyNot => IsValid ? "" : "Invalid UTCI Human Set";
        public override string TypeName => "UTCI Human Set";
        public override string TypeDescription => "Structured human/activity data for UTCI";

        public override IGH_Goo Duplicate()
        {
            if (Value == null) return new GH_UtciHumanSet();
            return new GH_UtciHumanSet(new UtciHumanSet
            {
                MetRate = Value.MetRate,
                AutoMet = Value.AutoMet,
                WalkSpeed = Value.WalkSpeed,
                Posture = Value.Posture,
                AutoClo = Value.AutoClo,
                CloValue = Value.CloValue,
                BodyWeight = Value.BodyWeight,
                BodyHeight = Value.BodyHeight,
                Age = Value.Age,
                Sex = Value.Sex
            });
        }

        public override string ToString()
        {
            if (Value == null) return "Null UTCI Human Set";
            return $"UTCI Human [M={Value.MetRate:F0}W/m2, autoM={(Value.AutoMet ? "Y" : "N")}, " +
                   $"v'={Value.WalkSpeed:F1}m/s, pos={(Value.Posture == 0 ? "std" : "sit")}, " +
                   $"Icl={Value.CloValue:F2}clo]";
        }
    }

    public class GH_UtciResultSet : GH_Goo<UtciResultSet>
    {
        public GH_UtciResultSet() : base(new UtciResultSet()) { }
        public GH_UtciResultSet(UtciResultSet rs) : base(rs) { }

        public override bool IsValid => Value != null;
        public override string IsValidWhyNot => IsValid ? "" : "Invalid EqT Result Set";
        public override string TypeName => "EqT Result Set";
        public override string TypeDescription => "Complete equivalent temperature simulation results";

        public override IGH_Goo Duplicate()
        {
            if (Value == null) return new GH_UtciResultSet();
            return new GH_UtciResultSet(new UtciResultSet
            {
                EquivalentTemperature = Value.EquivalentTemperature, DTS = Value.DTS,
                MeanSkinTemp = Value.MeanSkinTemp, CoreTemp = Value.CoreTemp,
                OralTemp = Value.OralTemp, RectalTemp = Value.RectalTemp,
                LastDTskDt = Value.LastDTskDt, TauPosMemory = Value.TauPosMemory,
                SweatRate = Value.SweatRate, Shivering = Value.Shivering,
                SkinBloodFlow = Value.SkinBloodFlow, SkinWettedness = Value.SkinWettedness,
                Q_convection = Value.Q_convection, Q_radiation = Value.Q_radiation,
                Q_evaporation = Value.Q_evaporation, Q_respiration = Value.Q_respiration,
                Q_metabolism = Value.Q_metabolism, Q_storage = Value.Q_storage
            });
        }

        public override string ToString()
        {
            if (Value == null) return "Null EqT Result";
            return $"EqT Results [EqT={Value.EquivalentTemperature:F1}C, DTS={Value.DTS:F2}, " +
                   $"Tsk={Value.MeanSkinTemp:F1}C, Tcore={Value.CoreTemp:F1}C]";
        }
    }

    public class GH_SimulationSettings : GH_Goo<SimulationSettings>
    {
        public GH_SimulationSettings() : base(new SimulationSettings()) { }
        public GH_SimulationSettings(SimulationSettings ss) : base(ss) { }

        public override bool IsValid => Value != null;
        public override string IsValidWhyNot => IsValid ? "" : "Invalid Simulation Settings";
        public override string TypeName => "Simulation Settings";
        public override string TypeDescription => "Base settings for human thermoregulation simulation";

        public override IGH_Goo Duplicate()
        {
            if (Value == null) return new GH_SimulationSettings();
            return new GH_SimulationSettings(new SimulationSettings
            {
                RefMetRate = Value.RefMetRate, RefWindSpeed = Value.RefWindSpeed,
                RefRH = Value.RefRH,
                AgeAttenuation = Value.AgeAttenuation,
                SexMetFactor = Value.SexMetFactor,
                TransientDurationMinutes = Value.TransientDurationMinutes,
                TransientTimeStep = Value.TransientTimeStep,
                BlpRelax = Value.BlpRelax
            });
        }

        public override string ToString()
        {
            if (Value == null) return "Null Simulation Settings";
            return $"SimSettings [Ref: M={Value.RefMetRate:F0}W/m2 v={Value.RefWindSpeed:F1}m/s " +
                   $"RH={Value.RefRH:F0}%, " +
                   $"Transient: {Value.TransientDurationMinutes:F0}min dt={Value.TransientTimeStep:F0}s " +
                   $"relax={Value.BlpRelax:F1}]";
        }
    }

}