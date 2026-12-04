using System.Windows.Controls;
using Wpf.Ui.Controls;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Keeps a <see cref="Slider"/> and a <see cref="NumberBox"/> in sync in both
/// directions. Range, ticks and decimal places stay with the page.
/// </summary>
internal static class NumericField
{
    private const double Tolerance = 1e-9;

    public static void Wire(Slider slider, NumberBox box)
    {
        var syncing = false;

        slider.ValueChanged += (_, e) =>
        {
            if (syncing)
            {
                return;
            }

            syncing = true;
            try
            {
                box.Value = e.NewValue;
            }
            finally
            {
                syncing = false;
            }
        };

        box.ValueChanged += (_, e) =>
        {
            // A cleared box (null) must not overwrite the slider value.
            if (syncing || e.NewValue is not { } value)
            {
                return;
            }

            syncing = true;
            try
            {
                if (Math.Abs(slider.Value - value) > Tolerance)
                {
                    slider.Value = value;
                }
            }
            finally
            {
                syncing = false;
            }
        };
    }
}
