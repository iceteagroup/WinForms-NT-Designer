using System.ComponentModel;

namespace Vendor.Gauges
{
    /// <summary>An entry of a legend: a component of the form, kept in the legend's <c>Entries</c>.</summary>
    [ToolboxItem(false)]
    [DesignTimeVisible(false)]
    public class LegendEntry : Component
    {
        /// <summary>The entry's caption.</summary>
        [DefaultValue("")]
        public string Text { get; set; } = "";
    }
}
