namespace Halex.Config;

/// <summary>Pure operations on mod profiles (named sets of packs).</summary>
public static class ModProfiles
{
    public static ModProfile Capture(ModsManifest m, string id, string name)
    {
        var p = new ModProfile
        {
            Id = id, Name = name,
            Packs = m.Packs.Where(x => x.Enabled).OrderBy(x => x.Priority).Select(x => new ModProfilePack { Id = x.Id, Priority = x.Priority, DisabledFiles = [.. x.DisabledFiles] }).ToList(),
        };
        m.Profiles.RemoveAll(x => x.Id == id);
        m.Profiles.Add(p); m.ActiveProfile = id;
        return p;
    }

    /// <summary>Packs listed in the profile are enabled with its priorities and per-file switches; every other pack is switched off.</summary>
    public static bool Activate(ModsManifest m, string id)
    {
        var p = m.Profiles.FirstOrDefault(x => x.Id == id);
        if (p is null) return false;
        foreach (var pack in m.Packs)
        {
            var e = p.Packs.FirstOrDefault(x => x.Id == pack.Id);
            pack.Enabled = e is not null;
            if (e is not null) { pack.Priority = e.Priority; pack.DisabledFiles = [.. e.DisabledFiles]; }
        }
        m.ActiveProfile = id;
        return true;
    }

    public static void Delete(ModsManifest m, string id) { m.Profiles.RemoveAll(x => x.Id == id); if (m.ActiveProfile == id) m.ActiveProfile = null; }

    public static string NewId(ModsManifest m, string name)
    {
        var baseId = new string(name.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        if (baseId.Length == 0) baseId = "profile";
        if (baseId.Length > 40) baseId = baseId[..40];
        var id = baseId; var n = 2;
        while (m.Profiles.Any(x => x.Id == id)) id = $"{baseId}-{n++}";
        return id;
    }
}
