using System.Windows.Controls;
using NumericUpDown = HandyControl.Controls.NumericUpDown;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Keeps a <see cref="Slider"/> and a HandyControl <see cref="NumericUpDown"/> in
/// sync in both directions. Range, ticks and decimal places stay with the page.
/// An empty or invalid box text does not raise <c>ValueChanged</c>, so it never
/// writes back to the slider.
/// </summary>
internal static class NumericRow
{
    private const double Tolerance = 1e-9;

    public static void Wire(Slider slider, NumericUpDown box)
    {
        ArgumentNullException.ThrowIfNull(slider);
        ArgumentNullException.ThrowIfNull(box);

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
                if (Math.Abs(box.Value - e.NewValue) > Tolerance)
                {
                    box.Value = e.NewValue;
                }
            }
            finally
            {
                syncing = false;
            }
        };

        box.ValueChanged += (_, e) =>
        {
            if (syncing)
            {
                return;
            }

            var value = e.Info;
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return;
            }

            // The box may allow a wider range than the slider; keep both on the
            // slider's range so the two controls cannot drift apart.
            var clamped = Math.Clamp(value, slider.Minimum, slider.Maximum);

            syncing = true;
            try
            {
                if (Math.Abs(box.Value - clamped) > Tolerance)
                {
                    box.Value = clamped;
                }

                if (Math.Abs(slider.Value - clamped) > Tolerance)
                {
                    slider.Value = clamped;
                }
            }
            finally
            {
                syncing = false;
            }
        };
    }
}
