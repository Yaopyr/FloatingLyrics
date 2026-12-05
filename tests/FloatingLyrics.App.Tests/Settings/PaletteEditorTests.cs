using System;
using System.IO;
using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using DataObject = System.Windows.DataObject;
using DragDropEffects = System.Windows.DragDropEffects;
using Point = System.Windows.Point;
using FloatingLyrics.App.Settings;
using FloatingLyrics.App.Settings.Controls;
using FloatingLyrics.App.Settings.Panels;
using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// The custom palette editor: the pure <see cref="PaletteEditor"/> model (add,
/// update, remove, move, the 16-colour cap, invalid hex and the empty list) plus
/// the wiring into the appearance panel and the write-through to
/// <see cref="SettingsSession"/>. WPF bodies run through <see cref="WpfTestHost"/>.
/// </summary>
public class PaletteEditorTests
{
    [Fact]
    public void TryAdd_AcceptsValidHexAndNormalizesIt()
    {
        var editor = new PaletteEditor();
        var changes = 0;
        editor.Changed += (_, _) => changes++;

        Assert.True(editor.TryAdd("ff8800"));

        Assert.Equal(new[] { "#FF8800" }, editor.Colors);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void TryAdd_RejectsInvalidHexWithoutChangingState()
    {
        var editor = new PaletteEditor();
        editor.TryAdd("#112233");
        var changes = 0;
        editor.Changed += (_, _) => changes++;

        Assert.False(editor.TryAdd("zzzzzz"));
        Assert.False(editor.TryAdd(string.Empty));
        Assert.False(editor.TryAdd("#12345"));

        Assert.Equal(new[] { "#112233" }, editor.Colors);
        Assert.Equal(0, changes);
    }

    [Fact]
    public void TryAdd_StopsAtSixteenColors()
    {
        var editor = new PaletteEditor();

        for (var i = 0; i < PaletteEditor.MaxColors; i++)
        {
            Assert.True(editor.TryAdd($"#{i:X2}{i:X2}{i:X2}"));
        }

        Assert.Equal(PaletteEditor.MaxColors, editor.Colors.Count);
        Assert.False(editor.CanAdd);
        Assert.False(editor.TryAdd("#FFFFFF"));
        Assert.Equal(PaletteEditor.MaxColors, editor.Colors.Count);
    }

    [Fact]
    public void RemoveAt_ChangesOrderAndAllowsAnEmptyList()
    {
        var editor = new PaletteEditor();
        editor.Load(["#112233", "#445566"]);

        editor.RemoveAt(0);
        Assert.Equal(new[] { "#445566" }, editor.Colors);

        editor.RemoveAt(0);
        Assert.Empty(editor.Colors);
        Assert.True(editor.CanAdd);
    }

    [Fact]
    public void Move_ReordersColors()
    {
        var editor = new PaletteEditor();
        editor.Load(["#000001", "#000002", "#000003"]);

        editor.Move(0, 2);
        Assert.Equal(new[] { "#000002", "#000003", "#000001" }, editor.Colors);

        editor.Move(2, 0);
        Assert.Equal(new[] { "#000001", "#000002", "#000003" }, editor.Colors);
    }

    [Fact]
    public void TryUpdate_RejectsInvalidValueAndKeepsTheList()
    {
        var editor = new PaletteEditor();
        editor.Load(["#112233"]);

        Assert.False(editor.TryUpdate(0, "nope"));
        Assert.Equal(new[] { "#112233" }, editor.Colors);

        Assert.True(editor.TryUpdate(0, "#aabbcc"));
        Assert.Equal(new[] { "#AABBCC" }, editor.Colors);
    }

    [Fact]
    public void Load_KeepsOnlyValidDistinctColors()
    {
        var editor = new PaletteEditor();

        editor.Load(["#112233", "bad", "#445566", "#112233"]);

        Assert.Equal(new[] { "#112233", "#445566" }, editor.Colors);
    }

    [Fact]
    public void EmptyEditor_ReportsEmptyColorsAndCanAdd()
    {
        var editor = new PaletteEditor();

        Assert.Empty(editor.Colors);
        Assert.True(editor.CanAdd);
    }

    [StaFact]
    public void View_LoadsColorsAndWritesAnAddedColorThroughTheSession() => WpfTestHost.Run(() =>
    {
        using var fixture = new ViewFixture();
        fixture.Session.Update(config => config.Appearance.CustomPalette = ["#112233"]);

        Assert.Equal(new[] { "#112233" }, fixture.View.Colors);

        Assert.True(fixture.View.TryAddColor("#ABCDEF"));

        Assert.Equal(new[] { "#112233", "#ABCDEF" }, fixture.Config.Current.Appearance.CustomPalette);
        Assert.Equal(new[] { "#112233", "#ABCDEF" }, fixture.View.Colors);
    });

    [StaFact]
    public void View_DoesNotWriteInvalidHex() => WpfTestHost.Run(() =>
    {
        using var fixture = new ViewFixture();
        fixture.Session.Update(config => config.Appearance.CustomPalette = ["#112233"]);
        var saves = 0;
        fixture.Session.SaveStatusChanged += status =>
        {
            if (status == SaveStatus.Saving)
            {
                saves++;
            }
        };

        Assert.False(fixture.View.TryAddColor("zzzzzz"));
        Assert.False(fixture.View.TryAddColor("#12345"));

        Assert.Equal(new[] { "#112233" }, fixture.Config.Current.Appearance.CustomPalette);
        Assert.Equal(0, saves);
    });

    [StaFact]
    public void View_ReflectsExternalChangesWithoutWritingBack() => WpfTestHost.Run(() =>
    {
        using var fixture = new ViewFixture();
        var saves = 0;
        fixture.Session.SaveStatusChanged += status =>
        {
            if (status == SaveStatus.Saving)
            {
                saves++;
            }
        };

        // A hand-edited file or hot reload goes through ConfigService directly;
        // the view must mirror it, not write it back.
        fixture.Config.Update(config => config.Appearance.CustomPalette = ["#0A0B0C"]);

        Assert.Equal(new[] { "#0A0B0C" }, fixture.View.Colors);
        Assert.Equal(0, saves);
    });

    [StaFact]
    public void AppearancePanel_ShowsTheEditorOnlyForTheCustomPalette() => WpfTestHost.Run(() =>
    {
        using var fixture = new PanelFixture();

        Assert.Equal(System.Windows.Visibility.Collapsed, fixture.Panel.CustomPaletteHost.Visibility);

        fixture.Session.Update(config =>
        {
            config.Appearance.Palette = PalettePreset.Custom;
            config.Appearance.ColorMode = ColorMode.RandomColor;
        });

        Assert.Equal(System.Windows.Visibility.Visible, fixture.Panel.CustomPaletteHost.Visibility);
        Assert.True(fixture.Panel.CustomPaletteHost.IsEnabled);
        Assert.IsType<PaletteEditorView>(fixture.Panel.CustomPaletteHost.Content);

        fixture.Session.Update(config => config.Appearance.ColorMode = ColorMode.SingleColor);

        Assert.Equal(System.Windows.Visibility.Visible, fixture.Panel.CustomPaletteHost.Visibility);
        Assert.False(fixture.Panel.CustomPaletteHost.IsEnabled);

        fixture.Session.Update(config => config.Appearance.Palette = PalettePreset.Neon);

        Assert.Equal(System.Windows.Visibility.Collapsed, fixture.Panel.CustomPaletteHost.Visibility);
    });

    [StaFact]
    public void View_DragDropReordersAndWritesOnce() => WpfTestHost.Run(() =>
    {
        var drag = new PaletteDragController((_, _) => DragDropEffects.Move);
        using var fixture = new ViewFixture(drag);
        fixture.Session.Update(config => config.Appearance.CustomPalette = ["#111111", "#222222", "#333333"]);
        var writes = 0;
        fixture.Session.Changed += _ => writes++;

        fixture.View.Drag.BeginTracking(fixture.View, 0, new Point(0, 0));
        Assert.True(fixture.View.Drag.StartDrag(new Point(10, 0), leftButtonPressed: true));
        Assert.True(fixture.View.Drag.Drop(2, new DataObject(PaletteDragController.DataFormat, 0)));

        Assert.Equal(new[] { "#222222", "#333333", "#111111" }, fixture.Config.Current.Appearance.CustomPalette);
        Assert.Equal(1, writes);
    });

    [StaFact]
    public void View_CancelledDragDoesNotWrite() => WpfTestHost.Run(() =>
    {
        var drag = new PaletteDragController((_, _) => DragDropEffects.None);
        using var fixture = new ViewFixture(drag);
        fixture.Session.Update(config => config.Appearance.CustomPalette = ["#111111", "#222222"]);
        var writes = 0;
        fixture.Session.Changed += _ => writes++;

        fixture.View.Drag.BeginTracking(fixture.View, 0, new Point(0, 0));
        Assert.True(fixture.View.Drag.StartDrag(new Point(10, 0), leftButtonPressed: true));
        // Esc or a drop outside a swatch never raises Drop; a drop without the
        // palette payload is likewise ignored.
        Assert.False(fixture.View.Drag.Drop(1, new DataObject()));

        Assert.Equal(new[] { "#111111", "#222222" }, fixture.Config.Current.Appearance.CustomPalette);
        Assert.Equal(0, writes);
    });

    [StaFact]
    public void View_PlainClickDoesNotReorder() => WpfTestHost.Run(() =>
    {
        var drag = new PaletteDragController((_, _) => DragDropEffects.Move);
        using var fixture = new ViewFixture(drag);
        fixture.Session.Update(config => config.Appearance.CustomPalette = ["#111111", "#222222"]);
        var writes = 0;
        fixture.Session.Changed += _ => writes++;

        fixture.View.Drag.BeginTracking(fixture.View, 0, new Point(0, 0));
        fixture.View.Drag.EndClick();

        Assert.False(fixture.View.Drag.CanDrop);
        Assert.False(fixture.View.Drag.StartDrag(new Point(10, 10), leftButtonPressed: true));
        Assert.Equal(0, writes);
    });

    /// <summary>A palette view bound to a real config service in a temp directory.</summary>
    private sealed class ViewFixture : IDisposable
    {
        private readonly TempWorkspace _workspace;

        public ViewFixture(PaletteDragController? drag = null)
        {
            _workspace = new TempWorkspace();
            Config = new ConfigService(
                new ConfigStore(_workspace.ConfigPath),
                Dispatcher.CurrentDispatcher);
            Session = new SettingsSession(Config);
            View = drag is null ? new PaletteEditorView() : new PaletteEditorView(drag);
            View.Initialize(Session);
        }

        public ConfigService Config { get; }

        public SettingsSession Session { get; }

        public PaletteEditorView View { get; }

        public void Dispose()
        {
            View.Dispose();
            Session.Dispose();
            Config.Dispose();
            _workspace.Dispose();
        }
    }

    /// <summary>An appearance panel bound to a real config service in a temp directory.</summary>
    private sealed class PanelFixture : IDisposable
    {
        private readonly TempWorkspace _workspace;

        public PanelFixture()
        {
            _workspace = new TempWorkspace();
            Config = new ConfigService(
                new ConfigStore(_workspace.ConfigPath),
                Dispatcher.CurrentDispatcher);
            Session = new SettingsSession(Config);
            Panel = new AppearancePanel();
            Panel.Initialize(Session);
        }

        public ConfigService Config { get; }

        public SettingsSession Session { get; }

        public AppearancePanel Panel { get; }

        public void Dispose()
        {
            Panel.Dispose();
            Session.Dispose();
            Config.Dispose();
            _workspace.Dispose();
        }
    }

    private sealed class TempWorkspace : IDisposable
    {
        public TempWorkspace()
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "FloatingLyrics.PaletteEditorTests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            ConfigPath = Path.Combine(Root, "config.json");
        }

        public string Root { get; }

        public string ConfigPath { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A locked temp file must not fail the test.
            }
        }
    }
}
