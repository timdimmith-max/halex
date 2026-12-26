using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Halex.Config;
using Halex.Core;
using Microsoft.Win32;
using Wpf.Ui.Controls;

namespace Halex.App;

internal sealed class ModsPage : UserControl
{
    private const int MaxFilesShown = 200;
    private readonly AppHost _h;
    private readonly HashCache _hashes;
    private StackPanel _body = new(), _profileHost = new(), _plan = new(), _conflicts = new(), _rows = new(), _library = new();
    private readonly HashSet<string> _open = [];
    private int _token;

    private sealed record PackView(ModPack Pack, PackMeta Meta, IReadOnlyList<PackFileInfo> Files);

    public ModsPage(AppHost h)
    {
        _h = h; _hashes = new HashCache(Path.Combine(h.Paths.Cache, "hashcache.json"));
        Content = Ui.Page("Mods", "Packs are folders under the mods directory that mirror Roblox's layout (e.g. content\\sounds\\ouch.ogg). Only content files are allowed; executables and scripts are always refused. Originals are backed up and restored when you switch a pack or file off.", out _body);
        _body.Children.Add(Ui.Row(Ui.Btn("Import pack…", PickAndImport, true, SymbolRegular.ArrowDownload24), Ui.Btn("Open mods folder", () => Ui.Open(_h.Paths.Mods), false, SymbolRegular.FolderOpen24), Ui.Btn("Rescan", Refresh, false, SymbolRegular.ArrowSync24)));
        _body.Children.Add(Ui.Note("You can also drop .zip packs anywhere on this page."));
        var library = Ui.Expander("Library", "Ready-made mods, downloaded from GitHub when you add one. They apply the next time you launch.", SymbolRegular.Library24, _library); _body.Children.Add(library);
        library.Expanded += async (_, e) => { if (e.OriginalSource == library && await ModLibrary.RefreshAsync(_h.Http, default)) RenderLibrary(); }; // new mods appear without a new Halex
        _body.Children.Add(Ui.Section("Profile")); _body.Children.Add(_profileHost);
        _body.Children.Add(Ui.Section("Next launch")); _body.Children.Add(_plan);
        _body.Children.Add(Ui.Section("Packs")); _body.Children.Add(_conflicts); _body.Children.Add(_rows);
        _body.Children.Add(Ui.Advanced(AdvancedContent()));

        AllowDrop = true; Background = Brushes.Transparent; // transparent, not null: null areas don't receive drops
        DragOver += (_, e) => { e.Effects = Zips(e).Length > 0 ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        Drop += (_, e) => { foreach (var z in Zips(e)) Import(z); };
        Refresh();
    }

    private static string[] Zips(DragEventArgs e) => (e.Data.GetData(DataFormats.FileDrop) as string[] ?? []).Where(f => f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)).ToArray();
    private ModEngine Engine => new(_h.Paths, _h.Mods, _h.SaveMods, _hashes);
    private string? Current => _h.State.CurrentVersion is { } g && new VersionStore(_h.Paths).IsComplete(g) ? g : null;

    /// <summary>Change the pack list; a launch may be reading it on another thread.</summary>
    private void Edit(Action change) { lock (_h.Mods) change(); _h.SaveMods(); }

    private void Refresh() { Engine.SyncPacks(); _h.SaveMods(); RenderLibrary(); RenderProfiles(); Reload(); }

    private void RenderLibrary()
    {
        _library.Children.Clear();
        foreach (var m in ModLibrary.All)
        {
            var has = ModLibrary.Installed(_h.Paths, m); Wpf.Ui.Controls.Button? b = null;
            b = Ui.Btn(has ? "Remove" : "Add", async () =>
            {
                if (has) { Remove(m); return; }
                b!.IsEnabled = false; b.Content = L.T("Downloading…");
                try { await ModLibrary.InstallAsync(_h.Http, _h.Paths, m, default); Engine.SyncPacks(); Edit(() => ModLibrary.Enable(_h.Mods, m)); }
                catch (Exception e) when (e is System.Net.Http.HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException or HalexException) { Serilog.Log.Warning(e, "library mod {Id}", m.Id); Ui.Info(L.T("Couldn't add this mod:") + " " + e.Message); }
                Refresh();
            }, false, has ? SymbolRegular.Delete24 : SymbolRegular.Add24);
            b.MinWidth = 110; b.Margin = default; System.Windows.Automation.AutomationProperties.SetName(b, L.T(has ? "Remove" : "Add") + " " + L.T(m.Name));
            _library.Children.Add(Ui.Card(m.Name, L.T(m.Description) + "  ·  " + m.Source, b));
        }
    }

    /// <summary>Roblox's own files come back at the next launch, because the pack no longer asks for them.</summary>
    private void Remove(LibraryMod m)
    {
        try { Directory.Delete(Path.Combine(_h.Paths.Mods, m.Id), true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Ui.Info(e.Message, "Mods"); }
        Refresh();
    }

    private void RenderProfiles()
    {
        _profileHost.Children.Clear();
        static string Label(ModProfile p) => p.Name.Length > 0 ? p.Name : p.Id;
        var active = _h.Mods.Profiles.FirstOrDefault(p => p.Id == _h.Mods.ActiveProfile);
        _profileHost.Children.Add(Ui.Choice("Active profile", "A profile remembers which packs are on, their order, and any switched-off files. Pick one to switch your whole setup.", ["(none)", .. _h.Mods.Profiles.Select(Label)], active is null ? "(none)" : Label(active), v =>
        {
            Edit(() => { if (_h.Mods.Profiles.FirstOrDefault(x => Label(x) == v) is { } p) ModProfiles.Activate(_h.Mods, p.Id); else _h.Mods.ActiveProfile = null; });
            Reload();
        }, 220));
        var nm = Ui.Input("Profile name", 200);
        _profileHost.Children.Add(Ui.Row(nm, Ui.Btn("Save current setup", () =>
        {
            var name = nm.Text.Trim();
            if (name.Length == 0) { Ui.Info("Name the profile first."); return; }
            Edit(() => ModProfiles.Capture(_h.Mods, ModProfiles.NewId(_h.Mods, name), name)); RenderProfiles();
        }, true, SymbolRegular.Save24), Ui.Btn("Delete selected", () =>
        {
            if (_h.Mods.ActiveProfile is not { } id || !Ui.Confirm("Delete this profile? Your packs stay as they are.", "Delete")) return;
            Edit(() => ModProfiles.Delete(_h.Mods, id)); RenderProfiles();
        }, false, SymbolRegular.Delete24)));
    }

    /// <summary>Reading and hashing packs can take seconds the first time: do it off the UI thread, then draw.</summary>
    private void Reload()
    {
        var token = ++_token; var g = Current; var eng = Engine;
        _plan.Children.Clear(); _plan.Children.Add(Ui.Note("Working out what would change…"));
        Task.Run(() =>
        {
            var conflicts = eng.Conflicts(); List<ModPack> packs; lock (_h.Mods) packs = [.. _h.Mods.Packs];
            var views = packs.OrderBy(p => p.Priority).ThenBy(p => p.Id, StringComparer.Ordinal).Select(p => new PackView(p, ModPackIO.ReadMeta(Path.Combine(_h.Paths.Mods, p.Id)), eng.PackFiles(p.Id, conflicts))).ToList();
            var plan = g is null ? null : eng.Plan(g, revertOnly: !_h.Settings.Mods.Enabled);
            _hashes.Save();
            return (conflicts, views, plan);
        }).ContinueWith(t => Dispatcher.InvokeAsync(() =>
        {
            if (token != _token) return;
            if (!t.IsCompletedSuccessfully) { Serilog.Log.Warning(t.Exception, "mods page"); _plan.Children.Clear(); _plan.Children.Add(Ui.Warn("Couldn't read the mods folder. Press Rescan to try again.")); return; }
            RenderPacks(t.Result.conflicts, t.Result.views); RenderPlan(t.Result.plan);
        }));
    }

    private void RenderPacks(IReadOnlyList<ModConflict> conflicts, List<PackView> views)
    {
        _rows.Children.Clear(); _conflicts.Children.Clear();
        if (conflicts.Count > 0)
        {
            _conflicts.Children.Add(Ui.Warn($"{conflicts.Count} file(s) are provided by more than one pack — the higher priority pack wins:"));
            foreach (var c in conflicts.Take(6)) _conflicts.Children.Add(Ui.Note($"  {c.Rel}   ← {c.Winner}  (over {string.Join(", ", c.Losers)})"));
            if (conflicts.Count > 6) _conflicts.Children.Add(Ui.Note($"  …and {conflicts.Count - 6} more"));
        }
        foreach (var (pack, meta, files) in views)
        {
            var name = meta.Name.Length > 0 ? meta.Name : pack.Id;
            var desc = $"{files.Count(f => f.Refused is null && !f.Disabled)} / {files.Count}" + (meta.Author.Length > 0 ? $"  ·  {meta.Author}" : "") + (meta.Description.Length > 0 ? "  ·  " + meta.Description : "");
            var isOpen = _open.Contains(pack.Id);
            var pr = Ui.Named(new NumberBox { Value = pack.Priority, Minimum = 0, Maximum = 1000, Width = 90, ToolTip = L.T("Priority (higher wins)"), SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden, Margin = new Thickness(0, 0, 8, 0) }, "Priority (higher wins)");
            pr.ValueChanged += (_, _) => { if (pr.Value is { } v && (int)v != pack.Priority) { Edit(() => pack.Priority = (int)v); Reload(); } };
            var tg = Ui.Switch(pack.Enabled, on => { Edit(() => pack.Enabled = on); Reload(); }, name); tg.Margin = new Thickness(12, 0, 0, 0);
            var right = new StackPanel { Orientation = Orientation.Horizontal };
            right.Children.Add(pr);
            right.Children.Add(Ui.Btn(isOpen ? "Hide files" : "Files", () => { if (!_open.Remove(pack.Id)) _open.Add(pack.Id); RenderPacks(conflicts, views); }));
            right.Children.Add(Ui.Btn("Export", () => Export(pack.Id))); right.Children.Add(tg);
            _rows.Children.Add(Ui.Card(name, desc, right));
            if (!isOpen) continue;
            foreach (var f in files.Take(MaxFilesShown))
            {
                var note = f.Refused is not null ? $"refused: {f.Refused}" : f.OverriddenBy is not null ? $"overridden by {f.OverriddenBy}" : null;
                var t = Ui.Switch(!f.Disabled && f.Refused is null, on =>
                {
                    Edit(() => { pack.DisabledFiles.RemoveAll(d => d.Equals(f.Rel, StringComparison.OrdinalIgnoreCase)); if (!on) pack.DisabledFiles.Add(f.Rel); });
                    Reload();
                }, f.Rel);
                t.IsEnabled = f.Refused is null;
                var side = new StackPanel { Orientation = Orientation.Horizontal };
                if (Thumbnail(Path.Combine(_h.Paths.Mods, pack.Id, f.Rel)) is { } img) side.Children.Add(img);
                side.Children.Add(t);
                var c = Ui.Card($"{f.Rel}   ({f.Size / 1024.0:0.#} KB)", note, side); c.Margin = new Thickness(28, 0, 0, 6); c.Padding = new Thickness(16, 8, 16, 8); _rows.Children.Add(c);
            }
            if (files.Count > MaxFilesShown) _rows.Children.Add(Ui.Note($"  …and {files.Count - MaxFilesShown} more"));
        }
        if (views.Count == 0) _rows.Children.Add(Ui.Note("No packs yet. Import one, or drop a folder into the mods directory."));
    }

    /// <summary>Small preview for formats Windows can decode; null for anything else, including a broken image.</summary>
    internal static System.Windows.Controls.Image? Thumbnail(string file) =>
        Path.GetExtension(file).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp" && Decode(file, 64) is { } b ? new() { Source = b, Height = 32, MaxWidth = 64, Margin = new Thickness(0, 0, 14, 0), Stretch = Stretch.Uniform } : null;

    internal static BitmapImage? Decode(string file, int height)
    {
        if (!File.Exists(file)) return null;
        try
        {
            var b = new BitmapImage(); b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad; b.CreateOptions = BitmapCreateOptions.IgnoreImageCache; // read now and let go of the file
            b.DecodePixelHeight = height; b.UriSource = new Uri(file); b.EndInit(); b.Freeze();
            return b;
        }
        catch (Exception e) when (e is NotSupportedException or IOException or ArgumentException or OverflowException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { return null; }
    }

    private void RenderPlan(ModPlan? p)
    {
        _plan.Children.Clear();
        if (p is null) { _plan.Children.Add(Ui.Note("Roblox isn't installed yet. Mods are applied the first time you join a game.")); return; }
        int N(string k) => p.Items.Count(i => i.Action == k);
        var sb = new System.Text.StringBuilder();
        foreach (var i in p.Items.Where(i => i.Action != "unchanged").Take(8)) sb.AppendLine($"{i.Action,-8} {i.Rel}   ({i.Pack})");
        if (p.Changes > 8) sb.AppendLine($"…and {p.Changes - 8} more");
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(Ui.Btn("Apply now", () => Run(!_h.Settings.Mods.Enabled), p.Changes > 0));
        var undo = Ui.Btn("Remove for now", () => Run(true)); undo.ToolTip = L.T("Puts the original files back. Packs that are switched on are applied again at the next launch."); right.Children.Add(undo);
        _plan.Children.Add(Ui.Card(p.Changes == 0 ? "Nothing to change" : $"{N("add")} to add · {N("replace")} to replace · {N("revert")} to restore", p.Changes == 0 ? "Your game folder already matches this setup. Mods are also applied automatically at every launch." : sb.ToString().TrimEnd(), right));
        foreach (var w in p.Warnings.Take(4)) _plan.Children.Add(Ui.Warn(w));
    }

    private void Run(bool revert)
    {
        if (Current is not { } g) return;
        if (ProcessProbe.PlayerRunningIn(_h.Paths.Version(g))) { Ui.Info("Roblox is running from this version. Close it first, or the change applies on the next launch."); return; }
        var eng = Engine;
        Task.Run(() => eng.Reconcile(g, revert)).ContinueWith(t => Dispatcher.InvokeAsync(() =>
        {
            if (t.IsCompletedSuccessfully) { var r = t.Result; Ui.Info($"Applied {r.Applied}, restored {r.Reverted}, unchanged {r.Unchanged}." + (r.Warnings.Count > 0 ? "\n\n" + string.Join("\n", r.Warnings.Take(5)) : "")); }
            else Ui.Info(t.Exception!.InnerException!.Message, "Mods");
            Reload();
        }));
    }

    private void Export(string id)
    {
        var d = new SaveFileDialog { FileName = id + ".zip", Filter = "Halex mod pack|*.zip" }; if (d.ShowDialog() != true) return;
        try { var n = ModPackIO.Export(_h.Paths, id, d.FileName); Ui.Info($"Exported {n} file(s). Refused files (executables, scripts) are never included."); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or HalexException) { Ui.Info(L.T("Couldn't export:") + " " + e.Message); }
    }

    private void PickAndImport()
    {
        var d = new OpenFileDialog { Filter = "Mod pack (*.zip)|*.zip", Multiselect = true }; if (d.ShowDialog() != true) return;
        foreach (var f in d.FileNames) Import(f);
    }

    private void Import(string zip)
    {
        var eng = Engine; var conflicts = eng.Conflicts();
        var inUse = _h.Mods.Packs.Where(p => p.Enabled).SelectMany(p => eng.PackFiles(p.Id, conflicts).Where(f => f.Refused is null).Select(f => f.Rel)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pv = ModPackIO.Preview(zip, inUse.Contains);
        if (pv.ArchiveProblem is not null) { Ui.Info(pv.ArchiveProblem, "Can't import"); return; }
        var lines = new List<string> { $"{(pv.Meta.Name.Length > 0 ? pv.Meta.Name : Path.GetFileNameWithoutExtension(zip))}  v{pv.Meta.Version}" + (pv.Meta.Author.Length > 0 ? $"  by {pv.Meta.Author}" : ""), $"{pv.Allowed} file(s) will be added ({pv.TotalBytes / 1048576.0:0.#} MB)." };
        if (pv.Refused > 0) lines.Add($"{pv.Refused} file(s) will be left out (not content files, or failed their checksum).");
        var over = pv.Items.Count(i => i.WouldOverride && i.Refused is null); if (over > 0) lines.Add($"{over} file(s) are already provided by a pack you have turned on.");
        foreach (var r in pv.Items.Where(i => i.Refused is not null).Take(4)) lines.Add($"   left out: {r.Rel} — {r.Refused}");
        lines.Add(""); lines.Add(L.T("The pack is added switched off."));
        if (pv.Allowed == 0) { Ui.Info(string.Join("\n", lines.Take(3)), "Nothing usable in this archive"); return; }
        if (!Ui.Confirm(string.Join("\n", lines), "Import")) return;
        try { var id = ModPackIO.Import(_h.Paths, zip); _open.Add(id); Refresh(); }
        catch (Exception e) when (e is HalexException or IOException or UnauthorizedAccessException) { Ui.Info(e.Message, "Import failed"); }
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
                ("Open backups", () => Ui.Open(backup), false)),
        ];
    }
}
