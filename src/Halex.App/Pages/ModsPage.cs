using System.Windows;
using System.Windows.Controls;
using Halex.Config;
using Halex.Core;
using Microsoft.Win32;
using Wpf.Ui.Controls;

namespace Halex.App;

internal sealed class ModsPage : UserControl
{
    private readonly AppHost _h;
    private readonly HashCache _hashes;
    private StackPanel _body = new(), _profileHost = new(), _plan = new(), _conflicts = new(), _rows = new();
    private readonly HashSet<string> _open = [];
    private int _planToken;

    public ModsPage(AppHost h)
    {
        _h = h; _hashes = new HashCache(Path.Combine(h.Paths.Cache, "hashcache.json"));
        Content = Ui.Page("Mods", "Packs are folders under the mods directory that mirror Roblox's layout (e.g. content\\sounds\\ouch.ogg). Only content files are allowed; executables and scripts are always refused. Originals are backed up and restored when you switch a pack or file off.", out _body);
        _body.Children.Add(Ui.Row(Ui.Btn("Import pack…", Import, true, SymbolRegular.ArrowDownload24), Ui.Btn("Open mods folder", () => Open(_h.Paths.Mods), false, SymbolRegular.FolderOpen24), Ui.Btn("Rescan", Refresh, false, SymbolRegular.ArrowSync24)));
        _body.Children.Add(Ui.Section("Profile")); _body.Children.Add(_profileHost);
        _body.Children.Add(Ui.Section("Next launch")); _body.Children.Add(_plan);
        _body.Children.Add(Ui.Section("Packs")); _body.Children.Add(_conflicts); _body.Children.Add(_rows);
        _body.Children.Add(Ui.Advanced(AdvancedContent()));
        Refresh();
    }

    private ModEngine Engine => new(_h.Paths, _h.Mods, _h.SaveMods, _hashes);
    private static void Open(string p) { Directory.CreateDirectory(p); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(p) { UseShellExecute = true })?.Dispose(); }
    private string? Current => _h.State.CurrentVersion is { } g && new VersionStore(_h.Paths).IsComplete(g) ? g : null;

    private void Refresh() { Engine.SyncPacks(); _h.SaveMods(); RenderProfiles(); RenderPacks(); RefreshPlan(); }
    private void Changed() { _h.SaveMods(); RenderProfiles(); RefreshPlan(); }

    private void RenderProfiles()
    {
        _profileHost.Children.Clear();
        var names = new[] { "(none)" }.Concat(_h.Mods.Profiles.Select(p => p.Name.Length > 0 ? p.Name : p.Id)).ToArray();
        var active = _h.Mods.Profiles.FirstOrDefault(p => p.Id == _h.Mods.ActiveProfile);
        _profileHost.Children.Add(Ui.Choice("Active profile", "A profile remembers which packs are on, their order, and any switched-off files. Pick one to switch your whole setup.", names, active is null ? "(none)" : (active.Name.Length > 0 ? active.Name : active.Id), v =>
        {
            if (v == "(none)") { _h.Mods.ActiveProfile = null; _h.SaveMods(); return; }
            var p = _h.Mods.Profiles.First(x => (x.Name.Length > 0 ? x.Name : x.Id) == v);
            if (_h.Mods.ActiveProfile == p.Id) return;
            ModProfiles.Activate(_h.Mods, p.Id); _h.SaveMods(); RenderPacks(); RefreshPlan();
        }, 220));
        var nm = new Wpf.Ui.Controls.TextBox { PlaceholderText = "Profile name", Width = 200, Margin = new Thickness(0, 0, 8, 0) };
        _profileHost.Children.Add(Ui.Row(nm, Ui.Btn("Save current setup", () =>
        {
            if (nm.Text.Trim().Length == 0) { Ui.Info("Name the profile first."); return; }
            ModProfiles.Capture(_h.Mods, ModProfiles.NewId(_h.Mods, nm.Text), nm.Text.Trim()); Changed();
        }, true, SymbolRegular.Save24), Ui.Btn("Delete selected", () => { if (_h.Mods.ActiveProfile is { } id) { ModProfiles.Delete(_h.Mods, id); Changed(); } }, false, SymbolRegular.Delete24)));
    }

    private void RenderPacks()
    {
        _rows.Children.Clear(); _conflicts.Children.Clear();
        var eng = Engine; var conflicts = eng.Conflicts();
        if (conflicts.Count > 0)
        {
            _conflicts.Children.Add(Ui.Warn($"{conflicts.Count} file(s) are provided by more than one pack — the higher priority pack wins:"));
            foreach (var c in conflicts.Take(6)) _conflicts.Children.Add(Ui.Note($"  {c.Rel}   ← {c.Winner}  (over {string.Join(", ", c.Losers)})"));
            if (conflicts.Count > 6) _conflicts.Children.Add(Ui.Note($"  …and {conflicts.Count - 6} more"));
        }
        foreach (var p in _h.Mods.Packs.OrderBy(p => p.Priority).ThenBy(p => p.Id))
        {
            var pack = p; var root = Path.Combine(_h.Paths.Mods, pack.Id);
            var meta = ModPackIO.ReadMeta(root); var files = eng.PackFiles(pack.Id);
            var title = (meta.Name.Length > 0 ? meta.Name : pack.Id) + (meta.Author.Length > 0 ? $"  ·  by {meta.Author}" : "");
            var desc = $"{files.Count(f => f.Refused is null && !f.Disabled)} of {files.Count} files active" + (meta.Description.Length > 0 ? "  ·  " + meta.Description : "");
            var isOpen = _open.Contains(pack.Id);
            var tg = new ToggleSwitch { IsChecked = pack.Enabled, OnContent = "", OffContent = "", Margin = new Thickness(12, 0, 0, 0) };
            tg.Click += (_, _) => { pack.Enabled = tg.IsChecked == true; Changed(); RenderPacks(); };
            var pr = new NumberBox { Value = pack.Priority, Minimum = 0, Maximum = 1000, Width = 90, ToolTip = "Priority (higher wins)", SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden, Margin = new Thickness(0, 0, 8, 0) };
            pr.ValueChanged += (_, _) => { if (pr.Value is { } v && (int)v != pack.Priority) { pack.Priority = (int)v; Changed(); } };
            var right = new StackPanel { Orientation = Orientation.Horizontal };
            right.Children.Add(pr); right.Children.Add(Ui.Btn(isOpen ? "Hide files" : "Files", () => { if (!_open.Remove(pack.Id)) _open.Add(pack.Id); RenderPacks(); })); right.Children.Add(Ui.Btn("Export", () => Export(pack.Id))); right.Children.Add(tg);
            _rows.Children.Add(Ui.Card(title, desc, right));
            if (!isOpen) continue;
            foreach (var f in files)
            {
                var rel = f.Rel; var note = f.Refused is not null ? $"refused: {f.Refused}" : f.OverriddenBy is not null ? $"overridden by {f.OverriddenBy}" : null;
                var t = new ToggleSwitch { IsChecked = !f.Disabled && f.Refused is null, IsEnabled = f.Refused is null, OnContent = "", OffContent = "" };
                t.Click += (_, _) => { pack.DisabledFiles.RemoveAll(d => d.Equals(rel, StringComparison.OrdinalIgnoreCase)); if (t.IsChecked != true) pack.DisabledFiles.Add(rel); Changed(); RenderPacks(); };
                var c = Ui.Card($"{rel}   ({f.Size / 1024.0:0.#} KB)", note, t); c.Margin = new Thickness(28, 0, 0, 6); c.Padding = new Thickness(16, 8, 16, 8); _rows.Children.Add(c);
            }
        }
        if (_h.Mods.Packs.Count == 0) _rows.Children.Add(Ui.Note("No packs yet. Import one, or drop a folder into the mods directory."));
    }

    private void RefreshPlan()
    {
        var token = ++_planToken; var g = Current; _plan.Children.Clear();
        if (g is null) { _plan.Children.Add(Ui.Note("Roblox isn't installed yet. Mods are applied the first time you join a game.")); return; }
        _plan.Children.Add(Ui.Note("Working out what would change…"));
        Task.Run(() => Engine.Plan(g)).ContinueWith(t => Dispatcher.InvokeAsync(() =>
        {
            if (token != _planToken) return;
            _plan.Children.Clear();
            if (!t.IsCompletedSuccessfully) { _plan.Children.Add(Ui.Note("Couldn't compute the preview.")); return; }
            var p = t.Result; var by = p.Items.GroupBy(i => i.Action).ToDictionary(x => x.Key, x => x.Count()); int N(string k) => by.GetValueOrDefault(k);
            var sb = new System.Text.StringBuilder();
            foreach (var i in p.Items.Where(i => i.Action != "unchanged").Take(8)) sb.AppendLine($"{i.Action,-8} {i.Rel}   ({i.Pack})");
            if (p.Changes > 8) sb.AppendLine($"…and {p.Changes - 8} more");
            var right = new StackPanel { Orientation = Orientation.Horizontal };
            right.Children.Add(Ui.Btn("Apply now", ApplyNow, p.Changes > 0)); right.Children.Add(Ui.Btn("Restore originals", RevertNow));
            _plan.Children.Add(Ui.Card(p.Changes == 0 ? "Nothing to change" : $"{N("add")} to add · {N("replace")} to replace · {N("revert")} to restore", p.Changes == 0 ? "Your game folder already matches this setup. Mods are also applied automatically at every launch." : sb.ToString().TrimEnd(), right));
            foreach (var w in p.Warnings.Take(4)) _plan.Children.Add(Ui.Warn(w));
        }));
    }

    private bool GuardRunning(string g)
    {
        if (!ProcessProbe.PlayerRunningIn(_h.Paths.Version(g))) return false;
        Ui.Info("Roblox is running from this version. Close it first, or the change applies on the next launch."); return true;
    }

    private void ApplyNow()
    {
        if (Current is not { } g || GuardRunning(g)) return;
        var r = Engine.Reconcile(g, revertOnly: !_h.Settings.Mods.Enabled);
        Ui.Info($"Applied {r.Applied}, restored {r.Reverted}, unchanged {r.Unchanged}." + (r.Warnings.Count > 0 ? "\n\n" + string.Join("\n", r.Warnings.Take(5)) : "")); RefreshPlan();
    }

    private void RevertNow()
    {
        if (Current is not { } g || GuardRunning(g)) return;
        var r = Engine.Reconcile(g, revertOnly: true);
        Ui.Info($"Restored {r.Reverted} file(s) to the originals." + (r.Warnings.Count > 0 ? "\n\n" + string.Join("\n", r.Warnings.Take(5)) : "")); RefreshPlan();
    }

    private void Export(string id)
    {
        var d = new SaveFileDialog { FileName = id + ".zip", Filter = "Halex mod pack|*.zip" }; if (d.ShowDialog() != true) return;
        try { var n = ModPackIO.Export(_h.Paths, id, d.FileName); Ui.Info($"Exported {n} file(s). Refused files (executables, scripts) are never included."); }
        catch (Exception e) when (e is IOException or HalexException) { Ui.Info("Couldn't export: " + e.Message); }
    }

    private void Import()
    {
        var d = new OpenFileDialog { Filter = "Mod pack (*.zip)|*.zip" }; if (d.ShowDialog() != true) return;
        var eng = Engine; var inUse = _h.Mods.Packs.Where(p => p.Enabled).SelectMany(p => eng.PackFiles(p.Id).Where(f => f.Refused is null).Select(f => f.Rel)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pv = ModPackIO.Preview(d.FileName, inUse.Contains);
        if (pv.ArchiveProblem is not null) { Ui.Info(pv.ArchiveProblem, "Can't import"); return; }
        var lines = new List<string> { $"{(pv.Meta.Name.Length > 0 ? pv.Meta.Name : Path.GetFileNameWithoutExtension(d.FileName))}  v{pv.Meta.Version}" + (pv.Meta.Author.Length > 0 ? $"  by {pv.Meta.Author}" : ""), $"{pv.Allowed} file(s) will be added ({pv.TotalBytes / 1048576.0:0.#} MB)." };
        if (pv.Refused > 0) lines.Add($"{pv.Refused} file(s) will be left out (not content files, or failed their checksum).");
        var over = pv.Items.Count(i => i.WouldOverride && i.Refused is null); if (over > 0) lines.Add($"{over} file(s) are already provided by a pack you have turned on.");
        foreach (var r in pv.Items.Where(i => i.Refused is not null).Take(4)) lines.Add($"   left out: {r.Rel} — {r.Refused}");
        lines.Add(""); lines.Add("The pack is added switched off.");
        if (pv.Allowed == 0) { Ui.Info(string.Join("\n", lines.Take(3)), "Nothing usable in this archive"); return; }
        if (!Ui.Confirm(string.Join("\n", lines), "Import")) return;
        try { var id = ModPackIO.Import(_h.Paths, d.FileName); _open.Add(id); Refresh(); }
        catch (Exception e) when (e is HalexException or ExtractionException or IOException) { Ui.Info("Refused: " + e.Message, "Import failed"); }
    }

    private UIElement[] AdvancedContent()
    {
        var backup = Path.Combine(_h.Paths.Cache, "ModBackup");
        long Size(string d) => Directory.Exists(d) ? Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) : 0;
        return
        [
            Ui.Card("Policy", $"Allowed folders: {string.Join(", ", ModEngine.AllowedRoots)}\nAllowed types: {string.Join(" ", ModEngine.AllowedExtensions.OrderBy(x => x))}\nAlways refused: {string.Join(" ", ModEngine.DeniedExtensions.OrderBy(x => x))}\nMaximum file size: {ModEngine.MaxFileBytes >> 20} MB"),
            Ui.Buttons("Housekeeping", $"Original-file backups use {Size(backup) / 1048576.0:0.#} MB. They are needed to restore files, so they are deleted only when their Roblox version is removed.",
                ("Forget file hashes", () => { var f = Path.Combine(_h.Paths.Cache, "hashcache.json"); if (File.Exists(f)) File.Delete(f); Ui.Info("Done. Hashes are recomputed on the next launch."); }, false),
                ("Open backups", () => Open(backup), false)),
        ];
    }
}
