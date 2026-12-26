using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Halex.Config;
using Halex.Core;
using Wpf.Ui.Controls;

namespace Halex.App;

internal sealed class FlagsPage : UserControl
{
    private readonly AppHost _h;
    private StackPanel _body = new(), _presets = new(), _rows = new(), _issues = new(), _profiles = new(), _stale = new();
    private readonly System.Windows.Controls.TextBox _raw = Ui.Editor(150, "Raw JSON");
    private readonly Dictionary<string, TextBlock> _labels = [];

    public FlagsPage(AppHost h)
    {
        _h = h;
        Content = Ui.Page("FastFlags", "Your own client flags, written to ClientAppSettings.json on every launch (Engine Settings adds friendly options underneath these). Roblox only accepts flags on its own list and silently ignores the rest; each flag below shows which it is.", out _body);
        _body.Children.Add(Ui.Section("Presets")); _body.Children.Add(_presets);
        _body.Children.Add(Ui.Section("Your flags")); _body.Children.Add(_rows);

        var name = Ui.Input("Flag name, e.g. FIntDebugForceMSAASamples", 330);
        var val = Ui.Input("Value", 140);
        _body.Children.Add(Ui.Row(name, val, Ui.Btn("Add / update", () => Add(name.Text, val.Text), true, SymbolRegular.Add24)));
        _body.Children.Add(_issues);

        _body.Children.Add(Ui.Advanced(
            Ui.Card("Flags Roblox accepts today", string.Join("\n", FlagValidator.Allowlist.Order(StringComparer.Ordinal))),
            Ui.Buttons("Check against your Roblox build", "Flags that no longer exist in the installed client do nothing. This scans the client file (read-only) for each name.", ("Check flags", CheckStale, true), ("Remove missing", RemoveStale, false)),
            _stale,
            Ui.Section("Raw JSON"), _raw,
            Ui.Row(Ui.Btn("Validate", () => Raw(false, false)), Ui.Btn("Merge", () => Raw(true, true), true), Ui.Btn("Replace all", () => Raw(true, false))),
            Ui.Section("Per-game profiles"),
            Ui.Note("A profile overrides flags for specific games (matched by place id from the join link). The highest priority wins; only one applies."),
            _profiles));
        Refresh(); RenderProfiles();
    }

    private void Save() { if (_h.FlagsStore.ReadOnly) Ui.Info("flags.json was written by a newer Halex; editing is disabled."); else _h.SaveFlags(); }

    private void Refresh()
    {
        _presets.Children.Clear(); _rows.Children.Clear(); _issues.Children.Clear(); _labels.Clear();
        foreach (var p in Presets.All)
            _presets.Children.Add(Ui.Toggle($"{p.Name}  ·  {p.Risk}", p.Description, _h.Flags.AppliedPresets.Contains(p.Id), on => { if (on) Presets.Apply(_h.Flags, p); else Presets.Unapply(_h.Flags, p); Save(); Refresh(); }));
        foreach (var (k, e) in _h.Flags.Flags.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            var key = k; var entry = e;
            var tg = Ui.Switch(entry.Enabled, on => { entry.Enabled = on; Save(); ShowIssues(); }, key); tg.Margin = new Thickness(0, 0, 12, 0);
            var v = Ui.Named(new Wpf.Ui.Controls.TextBox { Text = Wire(entry), Width = 130, Margin = new Thickness(0, 0, 8, 0) }, key);
            v.LostFocus += (_, _) => { entry.Value = Typed(key, v.Text); entry.Source = "user"; Save(); ShowIssues(); };
            var del = Ui.IconBtn("Delete flag", SymbolRegular.Delete24, () => { _h.Flags.Flags.Remove(key); Save(); Refresh(); });
            var lbl = new TextBlock { Text = key, Style = (Style)Application.Current.Resources["HalexCardTitle"], ToolTip = entry.Source, VerticalAlignment = VerticalAlignment.Center }; _labels[key] = lbl;
            var row = new Grid(); row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) }); row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var ok = FlagValidator.Allowlist.Contains(key);
            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; names.Children.Add(lbl);
            names.Children.Add(new TextBlock { Text = L.T(ok ? "Accepted by Roblox" : "Ignored by Roblox"), Style = (Style)Application.Current.Resources["HalexDim"], Foreground = ok ? Ui.Dimmed : (System.Windows.Media.Brush)Application.Current.Resources["SystemFillColorCautionBrush"] });
            row.Children.Add(names);
            var right = new StackPanel { Orientation = Orientation.Horizontal }; right.Children.Add(v); right.Children.Add(tg); right.Children.Add(del); Grid.SetColumn(right, 1); row.Children.Add(right);
            _rows.Children.Add(new Border { Style = (Style)Application.Current.Resources["HalexCard"], Child = row, Padding = new Thickness(18, 8, 12, 8) });
        }
        if (_h.Flags.Flags.Count == 0) _rows.Children.Add(Ui.Note("No flags set."));
        _raw.Text = JsonSerializer.Serialize(_h.Flags.Flags.ToDictionary(kv => kv.Key, kv => Wire(kv.Value)), Json.Options);
        ShowIssues();
    }

    private static string Wire(FlagEntry e) => e.Value is System.Text.Json.Nodes.JsonValue v ? FlagWireFormat.ToWire(v) : ""; // a hand-edited file can hold anything

    private static System.Text.Json.Nodes.JsonNode? Typed(string key, string text)
    {
        var kind = FlagValidator.KindOf(key);
        return kind == 'i' && long.TryParse(text, out var l) ? System.Text.Json.Nodes.JsonValue.Create(l)
             : kind == 'b' && bool.TryParse(text, out var b) ? System.Text.Json.Nodes.JsonValue.Create(b)
             : System.Text.Json.Nodes.JsonValue.Create(text);
    }

    private void Add(string name, string value)
    {
        name = name.Trim(); if (name.Length == 0) return;
        var e = new FlagEntry { Source = "user", Value = Typed(name, value) };
        var issues = FlagValidator.Validate(name, e).Where(i => i.Severity == Severity.Error).ToList();
        if (issues.Count > 0) { Ui.Info(string.Join("\n", issues.Select(i => i.Message)), "Flag refused"); return; }
        _h.Flags.Flags[name] = e; Save(); Refresh();
    }

    private void Raw(bool apply, bool merge)
    {
        try
        {
            var parsed = FlagValidator.ParseRaw(_raw.Text);
            var errs = FlagValidator.ValidateAll(parsed).Where(i => i.Severity == Severity.Error).ToList();
            if (errs.Count > 0) { Ui.Info(string.Join("\n", errs.Take(12).Select(i => $"{i.Flag}: {i.Message}")), "Not applied"); return; }
            if (!apply) { Ui.Info($"{parsed.Count} flags, no errors."); return; }
            if (!merge && _h.Flags.Flags.Count > 0 && !Ui.Confirm($"Replace all {_h.Flags.Flags.Count} of your flags with the {parsed.Count} in this text?", "Replace all")) return;
            if (!merge) _h.Flags.Flags.Clear();
            foreach (var (k, v) in parsed) _h.Flags.Flags[k] = v;
            Save(); Refresh();
        }
        catch (FormatException e) { Ui.Info(e.Message, "Invalid JSON"); }
    }

    private void ShowIssues()
    {
        _issues.Children.Clear();
        foreach (var i in FlagValidator.ValidateAll(_h.Flags.Flags.Where(f => f.Value.Enabled).ToDictionary()).Take(8)) _issues.Children.Add(Ui.Warn($"{(i.Severity == Severity.Error ? "✕" : "!")} {i.Flag}: {i.Message}"));
    }

    private void CheckStale()
    {
        _stale.Children.Clear(); _stale.Children.Add(Ui.Note("Checking…"));
        var names = _h.Flags.Flags.Keys.ToList();
        Task.Run(() => _h.CheckFlags(names)).ContinueWith(t => Dispatcher.InvokeAsync(() =>
        {
            _stale.Children.Clear(); var r = t.IsCompletedSuccessfully ? t.Result : null;
            if (r is null) { _stale.Children.Add(Ui.Note("Roblox isn't installed yet.")); return; }
            var missing = names.Where(n => !r[n]).ToList();
            foreach (var n in missing) if (_labels.TryGetValue(n, out var l) && !l.Text.StartsWith('✕')) l.Text = "✕ " + n;
            _stale.Children.Add(missing.Count == 0 ? Ui.Note("All flags exist in this Roblox build.") : Ui.Warn($"{missing.Count} flag(s) are not in this build and will be ignored: " + string.Join(", ", missing.Take(10))));
        }));
    }

    private void RemoveStale()
    {
        var names = _h.Flags.Flags.Keys.ToList(); var r = _h.CheckFlags(names);
        if (r is null) { Ui.Info("Roblox isn't installed yet."); return; }
        var gone = names.Where(n => !r[n]).ToList();
        if (gone.Count == 0) { Ui.Info("Nothing to remove."); return; }
        if (!Ui.Confirm($"Remove {gone.Count} flag(s) that this Roblox build doesn't know?\n\n" + string.Join("\n", gone.Take(10)), "Remove")) return;
        foreach (var n in gone) _h.Flags.Flags.Remove(n);
        Save(); Refresh(); _stale.Children.Clear();
    }

    // ---------- per-game profiles ----------
    private string ProfilePath(string id) => Path.Combine(_h.Paths.Config, "profiles", id + ".json");
    private void SaveProfile(Profile p) => new ConfigStore<Profile>(ProfilePath(p.Id), Profile.Current, Path.Combine(_h.Paths.Config, "backup")) { Value = p }.Save();

    private void RenderProfiles()
    {
        _profiles.Children.Clear();
        foreach (var p in _h.Profiles.ToList())
        {
            var prof = p;
            _profiles.Children.Add(Ui.Toggle(prof.Name.Length > 0 ? prof.Name : prof.Id, "Enabled", prof.Enabled, on => { prof.Enabled = on; SaveProfile(prof); }));
            _profiles.Children.Add(Ui.Text("Place ids", "Comma separated.", string.Join(",", prof.Match.PlaceIds), t => { prof.Match.PlaceIds = t.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => long.TryParse(x, out var n) ? n : 0).Where(n => n > 0).ToList(); SaveProfile(prof); }, 240));
            _profiles.Children.Add(Ui.Number("Priority", "Highest wins when several profiles match.", prof.Priority, 0, 1000, v => { prof.Priority = (int)v; SaveProfile(prof); }));
            _profiles.Children.Add(Ui.Text("Remove these flags", "Comma separated; switched off for this game.", string.Join(",", prof.Removals), t => { prof.Removals = t.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(); SaveProfile(prof); }, 260));
            var ov = Ui.Editor(80, "Overrides (flag → value):"); ov.Text = JsonSerializer.Serialize(prof.Overrides.ToDictionary(kv => kv.Key, kv => Wire(kv.Value)), Json.Options);
            ov.LostFocus += (_, _) =>
            {
                try
                {
                    var d = FlagValidator.ParseRaw(ov.Text, "profile");
                    if (FlagValidator.ValidateAll(d).Any(i => i.Severity == Severity.Error)) { Ui.Info("Some overrides are invalid; not saved."); return; }
                    prof.Overrides = d; SaveProfile(prof);
                }
                catch (FormatException e) { Ui.Info(e.Message, "Invalid JSON"); }
            };
            _profiles.Children.Add(Ui.Note("Overrides (flag → value):")); _profiles.Children.Add(ov);
            _profiles.Children.Add(Ui.Row(Ui.Btn("Delete profile", () => { if (!Ui.Confirm("Delete this profile? This can't be undone.", "Delete")) return; File.Delete(ProfilePath(prof.Id)); _h.Profiles.Remove(prof); RenderProfiles(); }, false, SymbolRegular.Delete24)));
        }
        var nm = Ui.Input("Profile name", 200); var pl = Ui.Input("Place id", 150);
        _profiles.Children.Add(Ui.Row(nm, pl, Ui.Btn("Create profile", () =>
        {
            var id = ModPackIO.Slug(nm.Text); if (nm.Text.Trim().Length == 0 || _h.Profiles.Any(x => x.Id == id)) { Ui.Info("Give the profile a new name."); return; }
            var p = new Profile { Id = id, Name = nm.Text.Trim(), Priority = 100 }; if (long.TryParse(pl.Text, out var place)) p.Match.PlaceIds.Add(place);
            _h.Profiles.Add(p); SaveProfile(p); RenderProfiles();
        }, true, SymbolRegular.Add24)));
        _profiles.Children.Add(Ui.Note("The place id is in the game's URL: roblox.com/games/<place id>/…"));
    }
}
