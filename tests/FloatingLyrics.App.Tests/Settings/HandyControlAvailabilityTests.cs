using System.Reflection;
using Xunit.Abstractions;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// Availability spike for the pinned HandyControls package. The design doc
/// section 12 is finalized from these assertions, so every later settings
/// window task can rely on them: a control asserted as absent here has to be
/// replaced by the fallback documented in the design doc.
/// </summary>
public class HandyControlAvailabilityTests
{
    private const string AssemblyName = "HandyControl";
    private const string ControlsNamespace = "HandyControl.Controls";

    private static readonly Assembly HandyControlAssembly = Assembly.Load(new AssemblyName(AssemblyName));

    private static readonly IReadOnlyDictionary<string, Type> ExportedControls = HandyControlAssembly
        .GetExportedTypes()
        .Where(type => !type.IsNested && type.Namespace == ControlsNamespace)
        .GroupBy(type => type.Name, StringComparer.Ordinal)
        .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

    private readonly ITestOutputHelper _output;

    public HandyControlAvailabilityTests(ITestOutputHelper output) => _output = output;

    private static string PackageDescription =>
        $"{HandyControlAssembly.GetName().Name} {HandyControlAssembly.GetName().Version}";

    private static bool ControlExists(string name) => ExportedControls.ContainsKey(name);

    private static Type RequireControl(string name)
    {
        Assert.True(ControlExists(name), $"{ControlsNamespace}.{name} is missing from {PackageDescription}.");
        return ExportedControls[name];
    }

    [Theory]
    [InlineData("Window")]
    [InlineData("TabControl")]
    [InlineData("NumericUpDown")]
    [InlineData("ComboBox")]
    [InlineData("TextBox")]
    [InlineData("ColorPicker")]
    [InlineData("Card")]
    [InlineData("Divider")]
    [InlineData("Badge")]
    [InlineData("Tag")]
    [InlineData("Dialog")]
    [InlineData("Notification")]
    [InlineData("Growl")]
    [InlineData("ButtonGroup")]
    [InlineData("SplitButton")]
    public void PlannedControl_ExistsInPinnedPackage(string controlName)
    {
        Assert.True(ControlExists(controlName), $"{ControlsNamespace}.{controlName} is missing from {PackageDescription}.");
    }

    // No hc:Slider type: the theme dictionary styles the native Slider instead
    // (implicit style keyed by System.Windows.Controls.Slider).
    [Fact]
    public void Slider_DoesNotExistInPinnedPackage()
    {
        Assert.False(ControlExists("Slider"), $"{ControlsNamespace}.Slider exists in {PackageDescription}; switch to Assert.True.");
    }

    // No hc:ToggleButton type: the theme dictionary styles the native ToggleButton
    // and ships a ToggleButtonSwitch style for the switch shape.
    [Fact]
    public void ToggleButton_DoesNotExistInPinnedPackage()
    {
        Assert.False(ControlExists("ToggleButton"), $"{ControlsNamespace}.ToggleButton exists in {PackageDescription}; switch to Assert.True.");
    }

    // No hc:Loading type: use LoadingCircle / LoadingLine / LoadingIndicator.
    [Fact]
    public void Loading_DoesNotExistInPinnedPackage()
    {
        Assert.False(ControlExists("Loading"), $"{ControlsNamespace}.Loading exists in {PackageDescription}; switch to Assert.True.");
    }

    // No hc:Button type: the theme dictionary styles the native Button instead.
    [Fact]
    public void Button_DoesNotExistInPinnedPackage()
    {
        Assert.False(ControlExists("Button"), $"{ControlsNamespace}.Button exists in {PackageDescription}; switch to Assert.True.");
    }

    [Fact]
    public void ToggleSwitch_DoesNotExistInPinnedPackage()
    {
        Assert.False(ControlExists("ToggleSwitch"), $"{ControlsNamespace}.ToggleSwitch exists in {PackageDescription}; switch to Assert.True.");
    }

    [Fact]
    public void Segmented_DoesNotExistInPinnedPackage()
    {
        Assert.False(ControlExists("Segmented"), $"{ControlsNamespace}.Segmented exists in {PackageDescription}; switch to Assert.True.");
    }

    [Fact]
    public void PackIcon_DoesNotExistInPinnedPackage()
    {
        Assert.False(ControlExists("PackIcon"), $"{ControlsNamespace}.PackIcon exists in {PackageDescription}; switch to Assert.True.");
    }

    [Fact]
    public void Alert_DoesNotExistInPinnedPackage()
    {
        Assert.False(ControlExists("Alert"), $"{ControlsNamespace}.Alert exists in {PackageDescription}; switch to Assert.True.");
    }

    [Fact]
    public void Toast_DoesNotExistInPinnedPackage()
    {
        Assert.False(ControlExists("Toast"), $"{ControlsNamespace}.Toast exists in {PackageDescription}; switch to Assert.True.");
    }

    [Fact]
    public void NumericUpDown_ValueIsDouble_AndValueChangedUsesFunctionEventArgsOfDouble()
    {
        var numericUpDown = RequireControl("NumericUpDown");

        var value = numericUpDown.GetProperty("Value", BindingFlags.Public | BindingFlags.Instance);
        Assert.NotNull(value);
        Assert.Equal(typeof(double), value!.PropertyType);

        var valueChanged = numericUpDown.GetEvent("ValueChanged", BindingFlags.Public | BindingFlags.Instance);
        Assert.NotNull(valueChanged);

        var handlerType = valueChanged!.EventHandlerType;
        Assert.NotNull(handlerType);
        Assert.Equal(typeof(EventHandler<>), handlerType!.GetGenericTypeDefinition());

        var argsType = handlerType.GetGenericArguments()[0];
        Assert.Equal("HandyControl.Data.FunctionEventArgs`1", argsType.GetGenericTypeDefinition().FullName);
        Assert.Equal(typeof(double), argsType.GetGenericArguments()[0]);

        _output.WriteLine(PackageDescription);
        _output.WriteLine($"NumericUpDown.Value: {value.PropertyType.FullName}");
        _output.WriteLine($"NumericUpDown.ValueChanged: {handlerType.FullName}");
    }
}
