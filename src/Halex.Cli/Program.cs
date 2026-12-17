using System.Text.Json;
using Halex.Config;
using Halex.Core;

// Dev/test harness over Halex.Core. Usage: halex-cli [--root <dir>] <verb> ...
var argv = args.ToList();
Paths? root = null;
if (argv.IndexOf("--root") is var ri and >= 0 && ri + 1 < argv.Count) { root = new Paths(argv[ri + 1]); argv.RemoveRange(ri, 2); }
var json = argv.Remove("--json");
var host = AppHost.Create(root);
var cmd = argv.FirstOrDefault() ?? "help"; var rest = argv.Skip(1).ToList();

object? Out(object o) { Console.WriteLine(json ? JsonSerializer.Serialize(o, Json.Options) : o?.ToString()); return o; }

try
{
    switch (cmd)
    {
        case "paths": Out(host.Paths.Root); break;
        case "version":
        {
            var r = await new VersionResolver(host.Http).ResolveAsync(rest.FirstOrDefault() ?? host.Settings.Launch.Channel, host.Settings.Launch.ChannelFallbackToProduction, default);
            Out(json ? r : $"{r.Guid} ({r.Channel}{(r.FromFallbackChannel ? ", fallback" : "")})"); break;
        }
        case "install":
        {
            // install = launch pipeline without spawning: resolve + download + extract
            var r = await new VersionResolver(host.Http).ResolveAsync(host.Settings.Launch.Channel, host.Settings.Launch.ChannelFallbackToProduction, default);
            var store = new VersionStore(host.Paths);
            var bases = host.Settings.Download.Mirrors.Select(LaunchPipeline.HostToUri).ToList();
            var dl = new Downloader(host.Http, new MirrorSelector(bases));
            var prefix = VersionResolver.ChannelPrefix(r.Channel);
            var records = PackageManifest.Parse(await dl.FetchTextAsync($"{prefix}{r.Guid}-rbxPkgManifest.txt", default));
            var last = -1;
            var did = await new Installer(host.Paths, store, new PackageCache(Path.Combine(host.Paths.Cache, "Packages")), dl)
                .InstallAsync(r.Guid, prefix, records, host.Settings.Download.MaxParallel, new Progress<InstallProgress>(p =>
                {
                    var pct = p.BytesTotal > 0 && p.Stage == "Downloading" ? (int)(100 * p.BytesDone / p.BytesTotal) : -1;
                    if (pct / 10 != last / 10 || p.Stage != "Downloading") { last = pct; Console.Error.WriteLine($"{p.Stage} {(pct >= 0 ? pct + "%" : $"{p.PackagesDone}/{p.PackagesTotal}")}"); }
                }), default);
            Out(did ? $"installed {r.Guid}" : $"{r.Guid} already installed"); break;
        }
        case "launch":
        {
            var req = LaunchRequest.Parse(rest.First(a => !a.StartsWith("--")));
            var o = await LaunchPipeline.RunAsync(host.MakeContext(), req, rest.Contains("--safe"), null, default);
            foreach (var n in o.Notices) Console.Error.WriteLine("notice: " + n);
            Out($"started pid {o.Player.Id} ({o.VersionGuid})"); break;
        }
        case "register": host.RegisterAll(); Out("registered"); break;
        case "unregister":
            foreach (var s in RegistryService.Schemes) host.Registry.Unregister(s, host.State.Registry);
            host.SaveState(); Out("unregistered"); break;
        case "status": foreach (var s in RegistryService.Schemes) Out(host.Registry.Status(s)); break;
        case "prune":
        {
            var store = new VersionStore(host.Paths);
            Out(string.Join(",", store.Prune(new HashSet<string>(store.List().Take(host.Settings.Versions.Keep + 1))))); break;
        }
        case "flags":
        {
            switch (rest.FirstOrDefault())
            {
                case "list": foreach (var (k, e) in host.Flags.Flags) Out($"{(e.Enabled ? "+" : "-")} {k} = {FlagWireFormat.ToWire(e.Value)}  [{e.Source}]"); break;
                case "set":
                {
                    var e = FlagValidator.ParseRaw($"{{\"{rest[1]}\": {(bool.TryParse(rest[2], out _) || long.TryParse(rest[2], out _) ? rest[2].ToLowerInvariant() : JsonSerializer.Serialize(rest[2]))}}}")[rest[1]];
                    var errs = FlagValidator.Validate(rest[1], e).Where(i => i.Severity == Severity.Error).ToList();
                    if (errs.Count > 0) { Console.Error.WriteLine(string.Join("\n", errs.Select(i => i.Message))); return 2; }
                    host.Flags.Flags[rest[1]] = e; host.SaveFlags(); Out("ok"); break;
                }
                case "unset": host.Flags.Flags.Remove(rest[1]); host.SaveFlags(); Out("ok"); break;
                case "preset":
                {
                    var p = Presets.All.First(x => x.Id == rest[1]);
                    if (rest.ElementAtOrDefault(2) == "off") Presets.Unapply(host.Flags, p); else Presets.Apply(host.Flags, p);
                    host.SaveFlags(); Out("ok"); break;
                }
                case "validate":
                    var issues = FlagValidator.ValidateAll(host.Flags.Flags); foreach (var i in issues) Out($"{i.Severity}: {i.Flag}: {i.Message}");
                    return issues.Any(i => i.Severity == Severity.Error) ? 2 : 0;
                default: Console.Error.WriteLine("flags list|set <name> <value>|unset <name>|preset <id> [off]|validate"); return 1;
            }
            break;
        }
        case "mods":
        {
            var eng = new ModEngine(host.Paths, host.Mods, host.SaveMods); eng.SyncPacks();
            switch (rest.FirstOrDefault())
            {
                case "list": foreach (var p in host.Mods.Packs) Out($"{(p.Enabled ? "+" : "-")} {p.Id} (priority {p.Priority})"); host.SaveMods(); break;
                case "enable" or "disable": host.Mods.Packs.First(p => p.Id == rest[1]).Enabled = rest[0] == "enable"; host.SaveMods(); Out("ok"); break;
                case "apply" or "revert":
                {
                    var g = host.State.CurrentVersion ?? new VersionStore(host.Paths).List().FirstOrDefault() ?? throw new HalexException("HLX-CLI-001", "no installed version");
                    var r = eng.Reconcile(g, revertOnly: rest[0] == "revert");
                    foreach (var w in r.Warnings) Console.Error.WriteLine("warn: " + w);
                    Out($"applied={r.Applied} reverted={r.Reverted} unchanged={r.Unchanged}"); break;
                }
                default: Console.Error.WriteLine("mods list|enable <id>|disable <id>|apply|revert"); return 1;
            }
            break;
        }
        case "doctor":
        {
            var ok = true; void Check(string n, bool good, string detail = "") { ok &= good; Out($"{(good ? "PASS" : "FAIL")}  {n} {detail}"); }
            var store = new VersionStore(host.Paths);
            foreach (var s in RegistryService.Schemes) { var st = host.Registry.Status(s); Out($"{(st.State == HandlerState.Registered ? "PASS" : "WARN")}  handler {s}: {st.State} {st.Command}"); }
            Check("installed versions", store.List().Count > 0, string.Join(",", store.List()));
            foreach (var m in host.Settings.Download.Mirrors)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                try { using var res = await host.Http.SendAsync(new HttpRequestMessage(HttpMethod.Head, $"https://{m}/version-0000000000000000-x")); Check("mirror " + m, true, $"{sw.ElapsedMilliseconds} ms (HTTP {(int)res.StatusCode})"); }
                catch (HttpRequestException e) { Check("mirror " + m, false, e.Message); }
            }
            try { var r = await new VersionResolver(host.Http).ResolveAsync("LIVE", false, default); Check("version api", true, r.Guid); } catch (DownloadException e) { Check("version api", false, e.Message); }
            Check("free disk (>2 GB)", new DriveInfo(Path.GetPathRoot(host.Paths.Root)!).AvailableFreeSpace > 2L << 30);
            Check("config writable", !host.SettingsStore.ReadOnly && !host.FlagsStore.ReadOnly);
            return ok ? 0 : 3;
        }
        case "schemas":
        {
            var dir = rest.FirstOrDefault() ?? "schemas"; Directory.CreateDirectory(dir);
            foreach (var (name, text) in SchemaExport.All()) File.WriteAllText(Path.Combine(dir, name), text);
            Out($"wrote {SchemaExport.All().Count} schema files to {dir}"); break;
        }
        case "presence-test":
        {
            // Shows a test activity on your Discord profile for 12 s using Halex's application id.
            using var c = new DiscordRPC.DiscordRpcClient(AppHost.DiscordAppId);
            var ready = new TaskCompletionSource<string>();
            c.OnReady += (_, e) => ready.TrySetResult($"connected as {e.User.Username}");
            c.OnConnectionFailed += (_, e) => ready.TrySetResult("connection failed (is the Discord desktop app running?)");
            c.OnError += (_, e) => ready.TrySetResult("error: " + e.Message);
            c.Initialize();
            var r = await Task.WhenAny(ready.Task, Task.Delay(8000)) == ready.Task ? ready.Task.Result : "timed out waiting for Discord";
            Console.WriteLine(r);
            if (r.StartsWith("connected")) { c.SetPresence(new DiscordRPC.RichPresence { Details = "Halex presence test", State = "playing Roblox", Timestamps = DiscordRPC.Timestamps.Now }); await Task.Delay(12000); c.ClearPresence(); }
            break;
        }
        case "keygen": { var (pub, priv) = SelfUpdater.GenerateKeys(); Console.WriteLine($"PUBLIC  (put in Release.PublicKeyB64): {pub}\nPRIVATE (keep secret, CI secret):       {priv}"); break; }
        case "sign":
        {
            // halex-cli sign <SHA256SUMS> -> writes <SHA256SUMS>.sig using HALEX_SIGNING_KEY (base64 PKCS#8)
            var key = Environment.GetEnvironmentVariable("HALEX_SIGNING_KEY") ?? throw new HalexException("HLX-CLI-002", "set HALEX_SIGNING_KEY");
            File.WriteAllBytes(rest[0] + ".sig", SelfUpdater.Sign(File.ReadAllBytes(rest[0]), key)); Out("signed"); break;
        }
        default:
            Console.WriteLine("verbs: paths version [channel] install launch <uri> [--safe] register unregister status prune flags mods doctor keygen sign <file>\nglobal: --root <dir> --json");
            return cmd == "help" ? 0 : 1;
    }
    return 0;
}
catch (Exception e) when (e is HalexException or UriException or FormatException or InvalidOperationException or IOException)
{
    Console.Error.WriteLine(Redactor.Scrub(e.Message)); return 2;
}
