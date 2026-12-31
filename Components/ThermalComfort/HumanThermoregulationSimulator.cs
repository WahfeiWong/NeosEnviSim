using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Grasshopper.Kernel;
using NeosEnviSim.Properties;
using ThermalComfort.Core;

namespace ThermalComfort
{
    /// <summary>
    /// Human thermoregulation simulator based on the UTCI-Fiala multi-node
    /// model (Fiala et al. 1999/2001/2012). Computes a Fiala-based equivalent
    /// temperature (EqT, UTCI-like) following Bröde et al. (2012): the air
    /// temperature of the reference environment (Tmrt = Ta, va = 0.5 m/s at
    /// 10 m, RH = 50% capped at 20 hPa, reference subject walking 1.1 m/s at
    /// M = 2.3 met with adaptive clothing) producing the same physiological
    /// response index (PCA combination of rectal, mean/facial skin
    /// temperatures, sweat rate, skin wettedness, skin blood flow and
    /// shivering sampled at 0.25x and 1x the exposure duration).
    ///
    /// Unlike the standard UTCI polynomial, the EqT is simulated with the
    /// full dynamic Fiala model and therefore depends on exposure duration
    /// (default 120 min = UTCI standard 30/120 min sampling) and on the
    /// individual state (activity, walking speed, clothing, posture, age,
    /// sex) of the simulated person.
    ///
    /// Wind speed input: supplied by Human Thermal Environment at 1.5 m
    /// pedestrian height; converted internally to the 10 m meteorological
    /// wind (UTCI convention) and to body-element level via the Oke (1987)
    /// logarithmic profile.
    ///
    /// References:
    /// - Fiala, D. et al. (1999). J Appl Physiol 87:1957-1972.
    /// - Fiala, D. et al. (2001). Int J Biometeorol 45:143-159.
    /// - Fiala, D. et al. (2012). Int J Biometeorol 56:429-441.
    /// - Havenith, G. et al. (2012). Int J Biometeorol 56:461-470.
    /// - Bröde, P. et al. (2012). Int J Biometeorol 56:481-494.
    /// </summary>
    public class HumanThermoregulationSimulator : GH_Component
    {
        public HumanThermoregulationSimulator()
            : base(
                "Human Thermoregulation Simulator",
                "HTsim",
                "UTCI-Fiala multi-node model (Fiala 1999/2001/2012) computing a simulated "
                    + "equivalent temperature (EqT, UTCI-like) per Bröde et al. (2012). "
                    + "Unlike the standard UTCI polynomial, the equivalent temperature "
                    + "reflects exposure duration (default 120 min, sampling at 30/120 min) "
                    + "and individual state (metabolic rate, walking speed, clothing, "
                    + "posture, age, sex). Wind input = pedestrian-height wind as from "
                    + "Human Thermal Environment (converted internally to the UTCI 10 m "
                    + "convention). Also outputs DTS (Fiala 2012).",
                "Neos",
                "Thermophysics"
            )
        { }

        public override GH_Exposure Exposure => GH_Exposure.primary;
        public override Guid ComponentGuid => new Guid("D3B24A30-7936-425F-8FEF-24068A244AEB");
        protected override System.Drawing.Bitmap Icon => Resources.icon_UTCIsim;

        protected override void RegisterInputParams(GH_Component.GH_InputParamManager pManager)
        {
            pManager.AddGenericParameter(
                "Human Thermal Environment",
                "HTE",
                "Structured weather data from Human Thermal Environment (list for batch)",
                GH_ParamAccess.list
            );
            pManager.AddGenericParameter(
                "Human Physiology",
                "HP",
                "Structured human/activity data from Human Physiology (list for batch). "
                    + "If single item, it is applied to all weather items.",
                GH_ParamAccess.list
            );
            pManager.AddGenericParameter(
                "SimBaseSet",
                "SBS",
                "Simulation base settings (optional). If not connected, uses UTCI reference "
                    + "defaults (M=135 W/m2, v=0.5 m/s at 10 m, RH=50%, duration 120 min, dt=60 s).",
                GH_ParamAccess.item
            );
            pManager[2].Optional = true;
            pManager.AddBooleanParameter(
                "Run",
                "Run",
                "Execute the simulation. Set to true to compute equivalent temperature.",
                GH_ParamAccess.item,
                false
            );
            pManager[3].Optional = true;
        }

        protected override void RegisterOutputParams(GH_Component.GH_OutputParamManager pManager)
        {
            pManager.AddNumberParameter(
                "EquivTemp",
                "EqT",
                "Fiala-based equivalent temperature (UTCI-like) [deg C]: reference air "
                    + "temperature producing the same physiological response index "
                    + "(Bröde et al. 2012). Depends on exposure duration and subject state.",
                GH_ParamAccess.list
            );
            pManager.AddNumberParameter(
                "DTS",
                "DTS",
                "Dynamic Thermal Sensation [-3 to +3] (Fiala et al. 2012) including "
                    + "transient dTsk/dt and positive-rate memory.",
                GH_ParamAccess.list
            );
            pManager.AddNumberParameter(
                "MeanSkinTemp",
                "Tsk",
                "Mean skin temperature [deg C], sensitivity-weighted per Fiala (Nadel coefficients).",
                GH_ParamAccess.list
            );
            pManager.AddNumberParameter(
                "CoreTemp",
                "Tco",
                "Hypothalamus (head core) temperature [deg C]",
                GH_ParamAccess.list
            );
            pManager.AddNumberParameter(
                "SweatRate",
                "Sw",
                "Total sweat rate [g/min] at simulation end",
                GH_ParamAccess.list
            );
            pManager.AddNumberParameter(
                "Shivering",
                "Sh",
                "Total shivering heat production [W] at simulation end",
                GH_ParamAccess.list
            );
        }

        protected override void SolveInstance(IGH_DataAccess DA)
        {
            var ghWSList = new List<GH_UtciWeatherSet>();
            var ghHSList = new List<GH_UtciHumanSet>();
            bool run = false;

            if (!DA.GetDataList(0, ghWSList))
                return;
            if (!DA.GetDataList(1, ghHSList))
                return;

            // Optional simulation base settings (with UTCI-like defaults)
            SimulationSettings ss = null;
            GH_SimulationSettings ssWrapper = null;
            if (DA.GetData(2, ref ssWrapper) && ssWrapper?.Value != null)
            {
                ss = ssWrapper.Value;
            }
            else
            {
                ss = new SimulationSettings
                {
                    RefMetRate = 135.0,
                    RefWindSpeed = 0.5,
                    RefRH = 50.0,
                    AgeAttenuation = 0.75,
                    SexMetFactor = 0.90,
                    TransientDurationMinutes = 120.0,
                    TransientTimeStep = 60.0,
                    BlpRelax = 0.85
                };
            }

            DA.GetData(3, ref run);
            if (!run)
                return;

            // Broadcast single HumanSet to all weather items
            int n = ghWSList.Count;
            if (ghHSList.Count == 1 && n > 1)
            {
                var single = ghHSList[0];
                ghHSList = Enumerable.Repeat(single, n).ToList();
            }
            else if (ghHSList.Count != n)
            {
                AddRuntimeMessage(
                    GH_RuntimeMessageLevel.Error,
                    "HumanSet count must be 1 or equal to WeatherSet count."
                );
                return;
            }

            for (int i = 0; i < n; i++)
            {
                if (ghWSList[i]?.Value == null)
                {
                    AddRuntimeMessage(
                        GH_RuntimeMessageLevel.Error,
                        $"WeatherSet item {i} is null."
                    );
                    return;
                }
            }

            if (n > 1000)
                AddRuntimeMessage(
                    GH_RuntimeMessageLevel.Remark,
                    $"Large batch: {n} items. This may take a while."
                );

            // One-time self-check of the model's neutral state against the
            // published Fiala values (Tsk,m = 34.3, T_hy = 37.0, Fiala 1999).
            FialaEqT.GetNeutralState(out double tskmSet, out double tHySet, out double tRectalSet);
            if (Math.Abs(tskmSet - 34.3) > 0.7 || Math.Abs(tHySet - 37.0) > 0.7)
            {
                AddRuntimeMessage(
                    GH_RuntimeMessageLevel.Remark,
                    $"Fiala neutral-state self-check: Tsk,m,set = {tskmSet:F2} degC "
                        + $"(published 34.3), T_hy,set = {tHySet:F2} degC (published 37.0). "
                        + "Deviation beyond 0.7 K may indicate a model calibration issue."
                );
            }

            var eqtList = new double[n];
            var dtsList = new double[n];
            var tskList = new double[n];
            var tcoList = new double[n];
            var swList = new double[n];
            var shList = new double[n];

            Parallel.For(
                0,
                n,
                i =>
                {
                    try
                    {
                        UtciWeatherSet w = ghWSList[i].Value;
                        UtciHumanSet h = ghHSList[i].Value ?? new UtciHumanSet();
                        UtciResultSet result = FialaEqT.Simulate(w, h, ss);

                        eqtList[i] = result.EquivalentTemperature;
                        dtsList[i] = result.DTS;
                        tskList[i] = result.MeanSkinTemp;
                        tcoList[i] = result.CoreTemp;
                        swList[i] = result.SweatRate;
                        shList[i] = result.Shivering;
                    }
                    catch
                    {
                        // Fail loudly: all outputs must be NaN, otherwise the
                        // default 0 degC would be misread as extreme cold.
                        eqtList[i] = double.NaN;
                        dtsList[i] = double.NaN;
                        tskList[i] = double.NaN;
                        tcoList[i] = double.NaN;
                        swList[i] = double.NaN;
                        shList[i] = double.NaN;
                    }
                }
            );

            // Extreme condition warning (transient physiological response)
            bool extremeHeatDetected = false;
            bool extremeColdDetected = false;
            for (int i = 0; i < n; i++)
            {
                if (tskList[i] > 38.5 || tcoList[i] > 39.0)
                    extremeHeatDetected = true;
                else if (tskList[i] < 10.0 || tcoList[i] < 33.0)
                    extremeColdDetected = true;
            }

            if (extremeHeatDetected)
            {
                AddRuntimeMessage(
                    GH_RuntimeMessageLevel.Warning,
                    "EXTREME HEAT WARNING: severe heat strain indicated.\n" +
                    "Skin temperature > 38.5°C or core temperature > 39.0°C at simulation end. The body's " +
                    "cooling capacity is exceeded. EqT reflects the reference temperature producing equivalent " +
                    "dynamic thermal strain, not a steady-state condition."
                );
            }

            if (extremeColdDetected)
            {
                AddRuntimeMessage(
                    GH_RuntimeMessageLevel.Warning,
                    "EXTREME COLD WARNING: severe cold strain indicated.\n" +
                    "Skin temperature < 10.0°C or core temperature < 33.0°C at simulation end. The body's heat " +
                    "conservation capacity is exceeded. EqT reflects the reference temperature producing " +
                    "equivalent dynamic thermal strain, not a steady-state condition."
                );
            }

            DA.SetDataList(0, eqtList);
            DA.SetDataList(1, dtsList);
            DA.SetDataList(2, tskList);
            DA.SetDataList(3, tcoList);
            DA.SetDataList(4, swList);
            DA.SetDataList(5, shList);
        }
    }
}
