using System;

namespace CustomControls;

/// <summary>
///  Adds a property to its control's quick actions (the smart tag) in the designer. WinForms-NT has this attribute in
///  System.Windows.Forms.Design; the designer finds it by its name, so a library can also declare its own, as here.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
internal sealed class DesignerActionListAttribute : Attribute
{
}
