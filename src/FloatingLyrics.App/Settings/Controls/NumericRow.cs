using System.Windows.Controls;
using NumericUpDown = HandyControl.Controls.NumericUpDown;
using TextBox = System.Windows.Controls.TextBox;

namespace FloatingLyrics.App.Settings.Controls;

/// <summary>
/// Keeps a <see cref="Slider"/> and a HandyControl <see cref="NumericUpDown"/> in
/// sync in both directions. Range, ticks and decimal places stay with the page.
/// Clearing the box and leaving it empty or invalid does not write back: the
/// control resets an empty box to 0 on focus loss, so that reset is ignored and
/// the last valid value is restored.
/// </summary>
internal static class NumericRow
{
    private const double Tolerance = 1e-9;

    public static void Wire(Slider slider, NumericUpDown box)
    {
        ArgumentNullException.ThrowIfNull(slider);
        ArgumentNullException.ThrowIfNull(box);

        var syncing = false;
        var lastValid = box.Value;
        var clearing = false;

        // HandyControl commits Value = 0 from TextBox_LostFocus when the box is
        // empty. The tunneling keyboard preview runs before that handler, while
        // the text is still empty, so the reset can be recognised here.
        box.PreviewLostKeyboardFocus += (_, e) =>
        {
            if (e.OriginalSource is TextBox textBox && IsEmptyOrInvalid(textBox.Text))
            {
                clearing = true;
            }
        };

        // The logical LostFocus bubbles after the control's own TextBox handler,
        // so the value it reset to 0 can be rolled back without touching the
        // slider (which was never written by the ignored ValueChanged).
        box.LostFocus += (_, _) =>
        {
            if (!clearing)
            {
                return;
            }

            clearing = false;
            syncing = true;
            try
            {
                if (Math.Abs(box.Value - lastValid) > Tolerance)
                {
                    box.Value = lastValid;
                }
            }
            finally
            {
                syncing = false;
            }
        };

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

                lastValid = box.Value;
            }
            finally
            {
                syncing = false;
            }
        };

        box.ValueChanged += (_, e) =>
        {
            if (syncing || clearing)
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

                var effective = box.Value;
                if (Math.Abs(slider.Value - effective) > Tolerance)
                {
                    slider.Value = effective;
                }

                lastValid = effective;
            }
            finally
            {
                syncing = false;
            }
        };
    }

    private static bool IsEmptyOrInvalid(string? text) =>
        string.IsNullOrWhiteSpace(text) || !double.TryParse(text, out _);
}
