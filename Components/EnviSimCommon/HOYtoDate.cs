using Grasshopper.Kernel;
using Grasshopper.Kernel.Types;
using NeosEnviSim.Properties;
using System;

namespace EnviSimCommonComponent
{
    public class HOYtoDateComponent : GH_Component
    {
        public HOYtoDateComponent()
          : base("HOY to Date", "HOYtoDate",
              "Converts an hour-of-year (HOY, 0-8759) to month, day, hour, and a human-readable date string. Assumes a standard 365-day year.",
              "Neos", "RadSim")
        {
        }

        protected override void RegisterInputParams(GH_InputParamManager pManager)
        {
            pManager.AddIntegerParameter("HOY", "HOY",
                "Hour of the year (0-8759, 0-based). 0 = Jan 1 00:00, 8759 = Dec 31 23:00.",
                GH_ParamAccess.item, 0);
        }

        protected override void RegisterOutputParams(GH_OutputParamManager pManager)
        {
            pManager.AddIntegerParameter("Month", "M",
                "Month of the year (1-12)", GH_ParamAccess.item);
            pManager.AddIntegerParameter("Day", "D",
                "Day of the month (1-31)", GH_ParamAccess.item);
            pManager.AddIntegerParameter("Hour", "H",
                "Hour of the day in 24-hour format (0-23)", GH_ParamAccess.item);
            pManager.AddTextParameter("Date", "Date",
                "Human-readable date and time string (e.g. 'Jan 1, 00:00')", GH_ParamAccess.item);
        }

        protected override void SolveInstance(IGH_DataAccess DA)
        {
            int hoy = 0;
            DA.GetData(0, ref hoy);

            // Clamp to valid range [0, 8759]
            hoy = Math.Max(0, Math.Min(8759, hoy));

            // Days in each month for a standard (non-leap) year
            int[] daysInMonth = { 31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31 };
            string[] monthNames = { "Jan", "Feb", "Mar", "Apr", "May", "Jun",
                                    "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" };

            int dayOfYear = hoy / 24;   // 0-based day of year (0 = Jan 1)
            int hour = hoy % 24;        // 0-23
            int day = dayOfYear + 1;    // Convert to 1-based day of year

            int month = 1;
            for (int i = 0; i < 12; i++)
            {
                if (day <= daysInMonth[i])
                {
                    month = i + 1;
                    break;
                }
                day -= daysInMonth[i];
            }

            string dateStr = $"{monthNames[month - 1]} {day}, {hour:D2}:00";

            DA.SetData(0, month);
            DA.SetData(1, day);
            DA.SetData(2, hour);
            DA.SetData(3, dateStr);
        }

        public override GH_Exposure Exposure => GH_Exposure.quarternary;
        protected override System.Drawing.Bitmap Icon => Resources.icon_HOYtoDate;
        public override Guid ComponentGuid => new Guid("FB3C387D-4FEC-429E-8384-A195372C9A29");
    }
}
