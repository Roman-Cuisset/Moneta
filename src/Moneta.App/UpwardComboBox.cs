using System.Windows.Controls.Primitives;

namespace Moneta.App;

public sealed class UpwardComboBox : ReferenceComboBox
{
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
