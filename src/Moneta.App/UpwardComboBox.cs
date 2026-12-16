using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Moneta.App;

public sealed class UpwardComboBox : ComboBox
{
    public UpwardComboBox()
    {
        DropDownOpened += (_, _) =>
        {
            // The shared template hides the empty border, but an open empty list would still
            // swallow Enter/Escape and look like a misfired control.
            if (Items.Count == 0) IsDropDownOpen = false;
        };
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("PART_Popup") is Popup popup)
        {
            popup.PlacementTarget = this;
            popup.Placement = PlacementMode.Top;
        }
    }
}
