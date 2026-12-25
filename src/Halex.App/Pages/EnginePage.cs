using System.Windows;
using System.Windows.Controls;
using Halex.Config;
using Wpf.Ui.Controls;

namespace Halex.App;

internal sealed class EnginePage : UserControl
{
    private readonly AppHost _h;
    private StackPanel _body = new(), _status = new(), _effective = new();
    private EngineSettings E => _h.Flags.Engine;

    public EnginePage(AppHost h) { _h = h; Build(); }

    private void Save() { if (_h.FlagsStore.ReadOnly) Ui.Info("flags.json was written by a newer Halex; editing is disabled."); else _h.SaveFlags(); }
    private void Changed() { E.Preset = null; Save(); Status(); }

    private void Build()
    {
        Content = Ui.Page("Engine Settings", "Friendly controls for how Roblox renders. Anything left on default keeps Roblox's own value. Changes apply the next time you launch.", out _body);
        _status = new StackPanel(); _effective = new StackPanel();

        _body.Children.Add(Ui.Section("Performance preset"));
        var presets = EngineCompiler.Presets.Select(p => (p.Name, (Action)(() => { _h.Flags.Engine = EngineCompiler.Clone(p.Settings); Save(); Build(); }), E.Preset == p.Id)).ToList();
        presets.Add(("Roblox defaults", () => { _h.Flags.Engine = new(); Save(); Build(); }, false));
        _body.Children.Add(Ui.Buttons("Start from a preset", EngineCompiler.Presets.FirstOrDefault(x => x.Id == E.Preset)?.Description ?? "Pick a starting point, then fine-tune below.", [.. presets]));

        _body.Children.Add(Ui.Section("Graphics"));
        _body.Children.Add(Ui.Choice("Renderer", "auto lets Roblox choose. Direct3D 11 is the safest manual choice; Vulkan can be faster or crash on some GPUs.", EngineCompiler.Renderers, E.Renderer, v => { E.Renderer = v; Changed(); }));
        _body.Children.Add(Ui.Choice("Anti-aliasing (MSAA)", "Smooths jagged edges; higher costs more GPU.", ["default", "off", "2x", "4x", "8x"], E.Msaa switch { 1 => "off", 2 => "2x", 4 => "4x", 8 => "8x", _ => "default" },
            v => { E.Msaa = v switch { "off" => 1, "2x" => 2, "4x" => 4, "8x" => 8, _ => null }; Changed(); }));
        _body.Children.Add(Ui.NumberOpt("Force quality level", "1 (lowest) to 21 (highest). Overrides the in-game graphics slider.", E.QualityLevel, 1, 21, v => { E.QualityLevel = v; Changed(); }));
        _body.Children.Add(Ui.NumberOpt("Detail (LOD) switch distance", "How far away detailed models stay detailed. 50–3000; Roblox default 250.", E.LodDistance, 50, 3000, v => { E.LodDistance = v; Changed(); }));
        _body.Children.Add(Ui.Toggle("Turn grass off", "Removes terrain grass for a clearer view and a lighter load.", E.GrassOff, v => { E.GrassOff = v; Changed(); }));
        _body.Children.Add(Ui.Toggle("Plain gray sky", "Replaces the sky with a flat gray.", E.GraySky, v => { E.GraySky = v; Changed(); }));
        _body.Children.Add(Ui.Toggle("Freeze voxel lighting", "Stops lighting updates for a lighter load. Shadows and light can look wrong.", E.PauseVoxelizer, v => { E.PauseVoxelizer = v; Changed(); }));
        _body.Children.Add(Ui.Toggle("Ignore Windows display scaling", "Renders at your monitor's real resolution. Sharper on scaled displays, but costs more GPU.", E.DisableDpiScale, v => { E.DisableDpiScale = v; Changed(); }));
        _body.Children.Add(Ui.Card("Frame rate", "Set it in Roblox itself: Esc → Settings → Maximum Frame Rate. Roblox no longer accepts it from launchers.", null, SymbolRegular.Info24));

        _body.Children.Add(Ui.Section("Status")); _body.Children.Add(_status);
        _body.Children.Add(Ui.Advanced(
            Ui.Buttons("Effective flags", "Everything written to ClientAppSettings.json for a normal launch, and where each flag comes from (engine < your flags < per-game profile).", ("Show", ShowEffective, false), ("Check against Roblox", Status, false)),
            _effective,
            Ui.Section("Currently ignored by Roblox"),
            Ui.Warn("Roblox only accepts flags on its own list, and these are not on it. Halex keeps them here in case Roblox allows them again; today they do nothing."),
            Ui.NumberOpt("FPS cap", "1–1000.", E.FpsCap, 1, 1000, v => { E.FpsCap = v; Changed(); }),
            Ui.Toggle("Show FPS counter", "In Roblox, press Shift+F5 instead.", E.ShowFps, v => { E.ShowFps = v; Changed(); }),
            Ui.NumberOpt("Physics send rate (Hz)", "5–120; Roblox default 15.", E.PhysicsSendRate, 5, 120, v => { E.PhysicsSendRate = v; Changed(); }),
            Ui.NumberOpt("Packet size (MTU)", "576–1492; Roblox default 1200.", E.Mtu, 576, 1492, v => { E.Mtu = v; Changed(); }),
            Ui.NumberOpt("Resend buffer", "64–4096; Roblox default 512.", E.ResendBuffer, 64, 4096, v => { E.ResendBuffer = v; Changed(); })));
        Status();
    }

    private void Status()
    {
        var names = E.Compile().Keys.ToList(); _status.Children.Clear();
        if (names.Count == 0) { _status.Children.Add(Ui.Note("All defaults: no engine flags will be written.")); return; }
        var ignored = names.Where(n => !FlagValidator.Allowlist.Contains(n)).ToList();
        _status.Children.Add(Ui.Note($"{names.Count} flag(s) will be written on the next launch; {names.Count - ignored.Count} of them are on Roblox's allowed list."));
        if (ignored.Count > 0) _status.Children.Add(Ui.Warn("Ignored by Roblox: " + string.Join(", ", ignored)));
        var status = _status;
        Task.Run(() => _h.CheckFlags(names)).ContinueWith(t => Dispatcher.InvokeAsync(() =>
        {
            if (status != _status || !t.IsCompletedSuccessfully || t.Result is not { } r) return; // nothing installed to compare with
            foreach (var m in names.Where(n => !r[n])) status.Children.Add(Ui.Warn($"{m} is not in this Roblox build and will be ignored."));
        }));
    }

    private void ShowEffective()
    {
        _effective.Children.Clear();
        var eff = ProfileResolver.Explain(_h.Flags, _h.Profiles, null);
        if (eff.Count == 0) _effective.Children.Add(Ui.Note("No flags: Roblox runs with its own settings."));
        foreach (var f in eff) _effective.Children.Add(Ui.Note($"{f.Name} = {f.Wire}    [{f.Source}]" + (FlagValidator.Allowlist.Contains(f.Name) ? "" : "    " + L.T("ignored by Roblox"))));
    }
}
