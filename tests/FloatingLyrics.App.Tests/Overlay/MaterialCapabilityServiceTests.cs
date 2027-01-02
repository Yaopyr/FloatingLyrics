using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Materials;

namespace FloatingLyrics.App.Tests.Overlay;

/// <summary>
/// Capability detection and fallback policy for real glass (ADR-0014): the
/// cheap environment gates map onto <see cref="GlyphMaterialCapabilities"/>
/// exactly, the expensive runtime probe is lazy (Standard-only users never pay
/// for it), a probe or per-line failure degrades to the material fallback with
/// a single log line, and the degraded state resets once the material is off so
/// glass can recover.
/// </summary>
public class MaterialCapabilityServiceTests
{
    private static readonly MaterialEnvironment ReadyEnvironment = new(
        Windows11: true,
        TransparencyEffectsEnabled: true,
        HighContrastEnabled: false,
        PowerSaverEnabled: false,
        SelfExtractReady: true);

    private static readonly MaterialRuntimeProbe ReadyProbe = new(
        Win2DActivationReady: true,
        CanvasDeviceReady: true,
        GlassCompositorAvailable: true);

    [Fact]
    public void Evaluate_AllGatesOpen_EqualsGlassReady()
    {
        var capabilities = MaterialCapabilityService.Evaluate(ReadyEnvironment, ReadyProbe);

        Assert.True(capabilities.CanUseRealGlass);
        Assert.Equal(GlyphMaterialCapabilities.GlassReady, capabilities);
    }

    [Fact]
    public void Evaluate_WithoutRuntimeProbe_IsUnavailableSoAnActiveMaterialFallsBack()
    {
        var capabilities = MaterialCapabilityService.Evaluate(ReadyEnvironment, null);

        Assert.False(capabilities.CanUseRealGlass);
        Assert.False(capabilities.Win2DActivationReady);
        Assert.False(capabilities.CanvasDeviceReady);
        Assert.False(capabilities.GlassCompositorAvailable);

        var resolution = GlyphMaterialPolicy.Resolve(GlyphMaterial.Acrylic, 0.8, capabilities);
        Assert.Equal(GlyphRenderMode.MaterialFallback, resolution.RenderMode);
    }

    [Theory]
    [InlineData("windows10")]
    [InlineData("transparency")]
    [InlineData("highcontrast")]
    [InlineData("powersaver")]
    [InlineData("selfextract")]
    public void Evaluate_EachClosedEnvironmentGate_DisablesRealGlass(string gate)
    {
        var environment = gate switch
        {
            "windows10" => ReadyEnvironment with { Windows11 = false },
            "transparency" => ReadyEnvironment with { TransparencyEffectsEnabled = false },
            "highcontrast" => ReadyEnvironment with { HighContrastEnabled = true },
            "powersaver" => ReadyEnvironment with { PowerSaverEnabled = true },
            _ => ReadyEnvironment with { SelfExtractReady = false },
        };

        var capabilities = MaterialCapabilityService.Evaluate(environment, ReadyProbe);

        Assert.False(capabilities.CanUseRealGlass);
        var resolution = GlyphMaterialPolicy.Resolve(GlyphMaterial.Frosted, 0.6, capabilities);
        Assert.Equal(GlyphRenderMode.MaterialFallback, resolution.RenderMode);
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void Evaluate_EachMissingRuntimeFlag_DisablesRealGlass(bool win2d, bool canvasDevice, bool compositor)
    {
        var probe = new MaterialRuntimeProbe(win2d, canvasDevice, compositor);

        var capabilities = MaterialCapabilityService.Evaluate(ReadyEnvironment, probe);

        Assert.False(capabilities.CanUseRealGlass);
        Assert.Equal(win2d, capabilities.Win2DActivationReady);
        Assert.Equal(canvasDevice, capabilities.CanvasDeviceReady);
    }

    [Fact]
    public void Evaluate_Windows10KeepsCompositorGateClosed_EvenWhenTheProbeIsReady()
    {
        var capabilities = MaterialCapabilityService.Evaluate(ReadyEnvironment with { Windows11 = false }, ReadyProbe);

        Assert.False(capabilities.GlassCompositorAvailable);
        Assert.True(capabilities.Win2DActivationReady);
    }

    [Fact]
    public void GetCapabilities_StandardOnly_DoesNotRunTheRuntimeProbe()
    {
        var probes = 0;
        using var service = new MaterialCapabilityService(() => ReadyEnvironment, () =>
        {
            probes++;
            return ReadyProbe;
        });

        var capabilities = service.GetCapabilities(materialActive: false);

        Assert.Equal(0, probes);
        Assert.False(capabilities.CanUseRealGlass);
    }

    [Fact]
    public void GetCapabilities_ActiveMaterial_ProbesOnceAndThenResolvesGlass()
    {
        var probes = 0;
        using var service = new MaterialCapabilityService(() => ReadyEnvironment, () =>
        {
            probes++;
            return ReadyProbe;
        });

        var first = service.GetCapabilities(materialActive: true);
        var second = service.GetCapabilities(materialActive: true);

        Assert.Equal(1, probes);
        Assert.True(first.CanUseRealGlass);
        Assert.True(second.CanUseRealGlass);
        Assert.Equal(GlyphRenderMode.Glass, GlyphMaterialPolicy.Resolve(GlyphMaterial.Acrylic, 0.5, second).RenderMode);
    }

    [Fact]
    public void GetCapabilities_ProbeThrows_DegradesOnceLogsOnceAndNeverThrows()
    {
        var probes = 0;
        var logs = new List<string>();
        using var service = new MaterialCapabilityService(
            () => ReadyEnvironment,
            () =>
            {
                probes++;
                throw new InvalidOperationException("no compositor");
            },
            (message, _) => logs.Add(message));

        var capabilities = service.GetCapabilities(materialActive: true);
        var again = service.GetCapabilities(materialActive: true);

        Assert.Equal(1, probes);
        Assert.False(capabilities.CanUseRealGlass);
        Assert.False(again.CanUseRealGlass);
        Assert.True(service.IsRuntimeDegraded);
        Assert.Single(logs);
        Assert.Equal(GlyphRenderMode.MaterialFallback, GlyphMaterialPolicy.Resolve(GlyphMaterial.Acrylic, 0.5, again).RenderMode);
    }

    [Fact]
    public void GetCapabilities_ProbeReturnsNotReady_DegradesAndResolvesFallback()
    {
        var logs = new List<string>();
        using var service = new MaterialCapabilityService(
            () => ReadyEnvironment,
            () => new MaterialRuntimeProbe(true, true, false),
            (message, _) => logs.Add(message));

        var capabilities = service.GetCapabilities(materialActive: true);

        Assert.False(capabilities.CanUseRealGlass);
        Assert.True(service.IsRuntimeDegraded);
        Assert.Single(logs);
    }

    [Fact]
    public void ReportGlassFailure_AfterReady_DegradesLogsOnceAndRaisesChanged()
    {
        var logs = new List<string>();
        using var service = new MaterialCapabilityService(() => ReadyEnvironment, () => ReadyProbe, (message, _) => logs.Add(message));
        var changed = 0;
        service.Changed += (_, _) => changed++;

        var ready = service.GetCapabilities(materialActive: true);
        Assert.True(ready.CanUseRealGlass);
        var changedWhenReady = changed;
        Assert.Equal(1, changedWhenReady);

        service.ReportGlassFailure("creating the glass presenter", new InvalidOperationException("boom"));
        service.ReportGlassFailure("updating a glass line", new InvalidOperationException("again"));

        Assert.False(service.Current.CanUseRealGlass);
        Assert.True(service.IsRuntimeDegraded);
        Assert.Single(logs);
        Assert.Equal(1, changed - changedWhenReady);
        Assert.Equal(GlyphRenderMode.MaterialFallback, GlyphMaterialPolicy.Resolve(GlyphMaterial.Acrylic, 0.5, service.Current).RenderMode);
    }

    [Fact]
    public void Refresh_AfterDegradeWhileMaterialStayedActive_DoesNotRetryOrLogAgain()
    {
        var probes = 0;
        var logs = new List<string>();
        using var service = new MaterialCapabilityService(
            () => ReadyEnvironment,
            () =>
            {
                probes++;
                return new MaterialRuntimeProbe(true, true, false);
            },
            (message, _) => logs.Add(message));

        service.GetCapabilities(materialActive: true);
        service.Refresh(materialActive: true);
        service.GetCapabilities(materialActive: true);

        Assert.Equal(1, probes);
        Assert.Single(logs);
        Assert.True(service.IsRuntimeDegraded);
    }

    [Fact]
    public void Refresh_AfterMaterialTurnedOff_ClearsTheDegradeSoGlassCanRecover()
    {
        var probes = 0;
        var logs = new List<string>();
        using var service = new MaterialCapabilityService(
            () => ReadyEnvironment,
            () =>
            {
                probes++;
                // First probe fails, the retry succeeds.
                return probes == 1 ? new MaterialRuntimeProbe(true, true, false) : ReadyProbe;
            },
            (message, _) => logs.Add(message));

        var degraded = service.GetCapabilities(materialActive: true);
        Assert.False(degraded.CanUseRealGlass);

        service.Refresh(materialActive: false);
        Assert.False(service.IsRuntimeDegraded);

        var recovered = service.GetCapabilities(materialActive: true);
        Assert.Equal(2, probes);
        Assert.True(recovered.CanUseRealGlass);
        Assert.Single(logs);
    }

    [Fact]
    public void Refresh_EnvironmentToggled_RaisesChangedAndUpdatesCurrent()
    {
        var environment = ReadyEnvironment;
        using var service = new MaterialCapabilityService(() => environment, () => ReadyProbe);
        var changed = 0;
        service.Changed += (_, _) => changed++;

        Assert.True(service.GetCapabilities(materialActive: true).CanUseRealGlass);
        var baseline = changed;

        environment = ReadyEnvironment with { TransparencyEffectsEnabled = false };
        service.Refresh(materialActive: false);

        Assert.False(service.Current.CanUseRealGlass);
        Assert.False(service.Current.TransparencyEffectsEnabled);
        Assert.Equal(baseline + 1, changed);

        environment = ReadyEnvironment with { PowerSaverEnabled = true };
        service.Refresh(materialActive: false);
        Assert.True(service.Current.PowerSaverEnabled);
        Assert.False(service.Current.CanUseRealGlass);
        Assert.Equal(baseline + 2, changed);

        environment = ReadyEnvironment;
        service.Refresh(materialActive: false);
        Assert.True(service.Current.CanUseRealGlass);
        Assert.Equal(baseline + 3, changed);
    }

    [Fact]
    public void EnvironmentProviderThrows_TreatedAsUnavailable()
    {
        using var service = new MaterialCapabilityService(
            () => throw new InvalidOperationException("registry"),
            () => ReadyProbe,
            (_, _) => { });

        var capabilities = service.GetCapabilities(materialActive: true);

        Assert.False(capabilities.CanUseRealGlass);
        Assert.False(capabilities.SelfExtractReady);
    }

    [Theory]
    [InlineData(GlyphMaterial.Standard, 0.5, false)]
    [InlineData(GlyphMaterial.Acrylic, 0.0, false)]
    [InlineData(GlyphMaterial.Acrylic, 0.01, true)]
    [InlineData(GlyphMaterial.Frosted, 1.0, true)]
    public void IsMaterialActive_OnlyTrueForNonStandardWithPositiveStrength(GlyphMaterial material, double strength, bool expected)
    {
        var appearance = new AppearanceConfig { Material = material, MaterialStrength = strength };

        Assert.Equal(expected, MaterialCapabilityService.IsMaterialActive(appearance));
    }
}
