using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Materials;

namespace FloatingLyrics.App.Tests.Overlay;

/// <summary>
/// Capability detection and fallback policy for real glass (ADR-0014): the
/// cheap environment gates (Windows 11, remote session, transparency effects,
/// high contrast, power saver, self-extract writability) map onto
/// <see cref="GlyphMaterialCapabilities"/> exactly, the expensive runtime probe
/// is lazy and only runs while every cheap gate is open (Standard-only users
/// and fallback systems never pay for it), a probe or per-line failure degrades
/// to the material fallback with a single log line and releases the shared
/// host, the shared host is released when the material turns off, and a lost
/// device degrades the service proactively so idle lines rebuild.
/// </summary>
public class MaterialCapabilityServiceTests
{
    private static readonly MaterialEnvironment ReadyEnvironment = new(
        Windows11: true,
        TransparencyEffectsEnabled: true,
        HighContrastEnabled: false,
        PowerSaverEnabled: false,
        SelfExtractReady: true,
        RemoteSession: false);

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
    [InlineData("remote")]
    public void Evaluate_EachClosedEnvironmentGate_DisablesRealGlass(string gate)
    {
        var environment = gate switch
        {
            "windows10" => ReadyEnvironment with { Windows11 = false },
            "transparency" => ReadyEnvironment with { TransparencyEffectsEnabled = false },
            "highcontrast" => ReadyEnvironment with { HighContrastEnabled = true },
            "powersaver" => ReadyEnvironment with { PowerSaverEnabled = true },
            "remote" => ReadyEnvironment with { RemoteSession = true },
            _ => ReadyEnvironment with { SelfExtractReady = false },
        };

        var capabilities = MaterialCapabilityService.Evaluate(environment, ReadyProbe);

        Assert.False(MaterialCapabilityService.EnvironmentAllowsGlass(environment));
        Assert.False(capabilities.CanUseRealGlass);
        Assert.Equal(environment.RemoteSession, capabilities.RemoteSession);
        if (environment.RemoteSession)
        {
            Assert.False(capabilities.GlassCompositorAvailable);
        }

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
    public void Evaluate_RemoteSessionKeepsCompositorGateClosed_EvenWhenTheProbeIsReady()
    {
        var capabilities = MaterialCapabilityService.Evaluate(ReadyEnvironment with { RemoteSession = true }, ReadyProbe);

        Assert.True(capabilities.RemoteSession);
        Assert.False(capabilities.GlassCompositorAvailable);
        Assert.False(capabilities.CanUseRealGlass);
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

    [Theory]
    [InlineData("windows10")]
    [InlineData("transparency")]
    [InlineData("highcontrast")]
    [InlineData("powersaver")]
    [InlineData("selfextract")]
    [InlineData("remote")]
    public void GetCapabilities_CheapGateClosed_NeverRunsTheRuntimeProbe(string gate)
    {
        var environment = gate switch
        {
            "windows10" => ReadyEnvironment with { Windows11 = false },
            "transparency" => ReadyEnvironment with { TransparencyEffectsEnabled = false },
            "highcontrast" => ReadyEnvironment with { HighContrastEnabled = true },
            "powersaver" => ReadyEnvironment with { PowerSaverEnabled = true },
            "remote" => ReadyEnvironment with { RemoteSession = true },
            _ => ReadyEnvironment with { SelfExtractReady = false },
        };
        var probes = 0;
        var host = new FakeHost();
        using var service = new MaterialCapabilityService(
            () => environment,
            () =>
            {
                probes++;
                return ReadyProbe;
            },
            host: host);

        var first = service.GetCapabilities(materialActive: true);
        var second = service.GetCapabilities(materialActive: true);

        // No CanvasDevice/Compositor/thread is ever created while a cheap gate
        // is closed: the material simply resolves to the clean fallback.
        Assert.Equal(0, probes);
        Assert.False(first.CanUseRealGlass);
        Assert.False(second.CanUseRealGlass);
        Assert.False(service.IsRuntimeDegraded);
        Assert.Equal(0, host.Releases);
        Assert.Equal(
            GlyphRenderMode.MaterialFallback,
            GlyphMaterialPolicy.Resolve(GlyphMaterial.Acrylic, 0.5, second).RenderMode);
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
        var host = new FakeHost();
        using var service = new MaterialCapabilityService(() => ReadyEnvironment, () => ReadyProbe, (message, _) => logs.Add(message), host);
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
        Assert.Equal(1, host.Releases);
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
    public void Refresh_MaterialTurnedOff_ReleasesTheSharedHost_AndReactivationProbesAgain()
    {
        var probes = 0;
        var host = new FakeHost();
        using var service = new MaterialCapabilityService(
            () => ReadyEnvironment,
            () =>
            {
                probes++;
                return ReadyProbe;
            },
            host: host);

        Assert.True(service.GetCapabilities(materialActive: true).CanUseRealGlass);
        Assert.Equal(1, probes);
        Assert.Equal(0, host.Releases);

        // Turning the material off (back to Standard) must not keep the
        // CanvasDevice/Compositor/dedicated thread alive: the host is released
        // and the runtime result forgotten, so Standard-only users pay nothing.
        service.Refresh(materialActive: false);
        Assert.Equal(1, host.Releases);
        Assert.False(service.Current.CanUseRealGlass);
        Assert.False(service.IsRuntimeDegraded);

        // Reactivating probes again and rebuilds the host from scratch.
        Assert.True(service.GetCapabilities(materialActive: true).CanUseRealGlass);
        Assert.Equal(2, probes);
        Assert.Equal(1, host.Releases);
    }

    [Fact]
    public void Refresh_CheapGateCloses_ReleasesTheSharedHostAndForgetsTheProbe()
    {
        var environment = ReadyEnvironment;
        var probes = 0;
        var host = new FakeHost();
        using var service = new MaterialCapabilityService(
            () => environment,
            () =>
            {
                probes++;
                return ReadyProbe;
            },
            host: host);

        Assert.True(service.GetCapabilities(materialActive: true).CanUseRealGlass);
        Assert.Equal(1, probes);

        // Transparency effects turned off while the material stays active: the
        // GPU host and its thread are released, the capability set degrades.
        environment = ReadyEnvironment with { TransparencyEffectsEnabled = false };
        service.Refresh(materialActive: true);

        Assert.Equal(1, host.Releases);
        Assert.False(service.Current.CanUseRealGlass);
        Assert.False(service.IsRuntimeDegraded);

        // Reopening the gate probes again with a fresh host.
        environment = ReadyEnvironment;
        service.Refresh(materialActive: true);
        Assert.Equal(1, probes);
        Assert.Equal(1, host.Releases);

        Assert.True(service.GetCapabilities(materialActive: true).CanUseRealGlass);
        Assert.Equal(2, probes);
    }

    [Fact]
    public void Refresh_EnvironmentToggled_RaisesChangedAndUpdatesCurrent()
    {
        var environment = ReadyEnvironment;
        var probes = 0;
        using var service = new MaterialCapabilityService(
            () => environment,
            () =>
            {
                probes++;
                return ReadyProbe;
            });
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
        // The host was released when the material turned off, so the current
        // set stays "glass unavailable" until the next activation probes.
        Assert.False(service.Current.CanUseRealGlass);
        Assert.Equal(1, probes);
        Assert.Equal(baseline + 3, changed);

        Assert.True(service.GetCapabilities(materialActive: true).CanUseRealGlass);
        Assert.Equal(2, probes);
        Assert.Equal(baseline + 4, changed);
    }

    [Fact]
    public void HostInvalidated_DegradesOnceProactively_EvenWithNoPresentingLine()
    {
        var logs = new List<string>();
        var host = new FakeHost();
        using var service = new MaterialCapabilityService(() => ReadyEnvironment, () => ReadyProbe, (message, _) => logs.Add(message), host);
        var changed = 0;
        service.Changed += (_, _) => changed++;

        Assert.True(service.GetCapabilities(materialActive: true).CanUseRealGlass);
        var changedWhenReady = changed;

        // The shared device was lost while the line was idle (no Present ran):
        // the host raises Invalidated and the service degrades immediately so
        // the overlay rebuilds every glass line as the clean fallback.
        host.Invalidate();
        host.Invalidate();

        Assert.False(service.Current.CanUseRealGlass);
        Assert.True(service.IsRuntimeDegraded);
        Assert.Single(logs);
        Assert.Equal(1, host.Releases);
        Assert.Equal(1, changed - changedWhenReady);
        Assert.Equal(
            GlyphRenderMode.MaterialFallback,
            GlyphMaterialPolicy.Resolve(GlyphMaterial.Acrylic, 0.5, service.Current).RenderMode);

        // Recovery still requires turning the material off (or a restart).
        service.Refresh(materialActive: false);
        Assert.False(service.IsRuntimeDegraded);
        Assert.True(service.GetCapabilities(materialActive: true).CanUseRealGlass);
    }

    [Fact]
    public void Dispose_ReleasesTheHostWhenGlassHadBeenProbed()
    {
        var probes = 0;
        var host = new FakeHost();
        var service = new MaterialCapabilityService(
            () => ReadyEnvironment,
            () =>
            {
                probes++;
                return ReadyProbe;
            },
            host: host);
        Assert.True(service.GetCapabilities(materialActive: true).CanUseRealGlass);

        service.Dispose();
        service.Dispose();

        Assert.Equal(1, host.Releases);
        Assert.Equal(GlyphMaterialCapabilities.Unavailable, service.GetCapabilities(materialActive: true));
        Assert.Equal(1, probes);

        // A disposed service ignores late host notifications.
        host.Invalidate();
        Assert.Equal(1, host.Releases);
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

    /// <summary>Test double for the shared composition host lifetime.</summary>
    internal sealed class FakeHost : IGlassHostLifetime
    {
        public int Releases { get; private set; }

        public event EventHandler? Invalidated;

        public void Release() => Releases++;

        /// <summary>Simulates the shared device being lost.</summary>
        public void Invalidate() => Invalidated?.Invoke(this, EventArgs.Empty);
    }
}
