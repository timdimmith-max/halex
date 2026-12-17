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
    private void Changed(bool rebuild = false) { E.Preset = null; Save(); if (rebuild) Build(); else Status(); }

    private void Build()
    {
        Content = Ui.Page("Engine Settings", "Friendly controls for how Roblox renders and networks. Anything left on default keeps Roblox's own value. Changes apply the next time you launch.", out _body);
        _status = new StackPanel(); _effective = new StackPanel();

        _body.Children.Add(Ui.Section("Performance preset"));
        var presets = EngineCompiler.Presets.Select(p => (p.Name, (Action)(() => { _h.Flags.Engine = EngineCompiler.Clone(p.Settings); Save(); Build(); }), E.Preset == p.Id)).ToList();
        presets.Add(("Roblox defaults", () => { _h.Flags.Engine = new(); Save(); Build(); }, false));
        _body.Children.Add(Ui.Buttons("Start from a preset", E.Preset is { } id ? EngineCompiler.Presets.First(x => x.Id == id).Description : "Pick a starting point, then fine-tune below.", [.. presets]));

        _body.Children.Add(Ui.Section("Renderer & frame rate"));
        _body.Children.Add(Ui.Choice("Renderer", "auto lets Roblox choose. Direct3D 11 is the safest manual choice; Vulkan can be faster or crash on some GPUs.", EngineCompiler.Renderers, E.Renderer, v => { E.Renderer = v; Changed(); }));
        var fps = new[] { "default", "60", "144", "240", "unlimited" };
        _body.Children.Add(Ui.Choice("Frame rate cap", "Quick choices; use the box below for any other value.", fps, E.FpsCap switch { null => "default", 60 => "60", 144 => "144", 240 => "240", 1000 => "unlimited", _ => "default" },
            v => { E.FpsCap = v switch { "default" => null, "unlimited" => 1000, _ => int.Parse(v) }; Changed(true); }));
        _body.Children.Add(Ui.NumberOpt("Custom FPS cap", "1–1000.", E.FpsCap, 1, 1000, v => { E.FpsCap = v; Changed(); }));

        _body.Children.Add(Ui.Section("Graphics"));
        _body.Children.Add(Ui.Choice("Anti-aliasing (MSAA)", "Smooths jagged edges; higher costs more GPU.", ["default", "off", "2x", "4x", "8x"], E.Msaa switch { null => "default", 1 => "off", 2 => "2x", 4 => "4x", 8 => "8x", _ => "default" },
            v => { E.Msaa = v switch { "off" => 1, "2x" => 2, "4x" => 4, "8x" => 8, _ => null }; Changed(); }));
        _body.Children.Add(Ui.NumberOpt("Force quality level", "1 (lowest) to 21 (highest). Overrides the in-game graphics slider.", E.QualityLevel, 1, 21, v => { E.QualityLevel = v; Changed(); }));
        _body.Children.Add(Ui.NumberOpt("Detail (LOD) switch distance", "How far away detailed models stay detailed. 50–3000; Roblox default 250.", E.LodDistance, 50, 3000, v => { E.LodDistance = v; Changed(); }));
        _body.Children.Add(Ui.Toggle("Turn grass off", "Removes terrain grass for a clearer view and a lighter load.", E.GrassOff, v => { E.GrassOff = v; Changed(); }));
        _body.Children.Add(Ui.Toggle("Show FPS counter", "Shows Roblox's built-in frame-rate overlay.", E.ShowFps, v => { E.ShowFps = v; Changed(); }));

        _body.Children.Add(Ui.Section("Network & latency"));
        _body.Children.Add(Ui.Warn("Experimental: small changes can help on unstable connections or hurt on good ones. Leave blank unless you are testing."));
        _body.Children.Add(Ui.NumberOpt("Physics send rate (Hz)", "How often your character's physics are sent. 5–120; Roblox default 15.", E.PhysicsSendRate, 5, 120, v => { E.PhysicsSendRate = v; Changed(); }));
        _body.Children.Add(Ui.NumberOpt("Packet size (MTU)", "576–1492; Roblox default 1200.", E.Mtu, 576, 1492, v => { E.Mtu = v; Changed(); }));
        _body.Children.Add(Ui.NumberOpt("Resend buffer", "64–4096; Roblox default 512.", E.ResendBuffer, 64, 4096, v => { E.ResendBuffer = v; Changed(); }));

        _body.Children.Add(Ui.Section("Status")); _body.Children.Add(_status);
        _body.Children.Add(Ui.Advanced(
            Ui.Buttons("Effective flags", "Everything written to ClientAppSettings.json for a normal launch, and where each flag comes from (engine < your flags < per-game profile).", ("Show", ShowEffective, false), ("Check against Roblox", Status, false)),
            _effective,
            Ui.Action("Reset engine settings", "Back to Roblox's own values.", "Reset", () => { _h.Flags.Engine = new(); Save(); Build(); })));
        Status();
    }

    private void Status()
    {
        var flags = E.Compile(); _status.Children.Clear();
        if (flags.Count == 0) { _status.Children.Add(Ui.Note("All defaults: no engine flags will be written.")); return; }
        _status.Children.Add(Ui.Note($"{flags.Count} flag(s) will be written on the next launch. Checking them against your Roblox build…"));
        var names = flags.Keys.ToList();
        Task.Run(() => _h.CheckFlags(names)).ContinueWith(t => Dispatcher.InvokeAsync(() =>
        {
            _status.Children.Clear(); var r = t.IsCompletedSuccessfully ? t.Result : null;
            if (r is null) { _status.Children.Add(Ui.Note($"{flags.Count} flag(s) will be written on the next launch. Roblox isn't installed yet, so names can't be checked against it.")); return; }
            var missing = names.Where(n => !r[n]).ToList();
            _status.Children.Add(Ui.Note($"{flags.Count} flag(s) will be written; {flags.Count - missing.Count} confirmed present in your Roblox build."));
            foreach (var m in missing) _status.Children.Add(Ui.Warn($"{m} is not in this Roblox build and will be ignored."));
        }));
    }

    private void ShowEffective()
    {
        _effective.Children.Clear();
        var eff = ProfileResolver.Explain(_h.Flags, _h.Profiles, null);
        if (eff.Count == 0) _effective.Children.Add(Ui.Note("No flags: Roblox runs with its own settings."));
        foreach (var f in eff) _effective.Children.Add(Ui.Note($"{f.Name} = {f.Wire}    [{f.Source}]"));
    }
}
