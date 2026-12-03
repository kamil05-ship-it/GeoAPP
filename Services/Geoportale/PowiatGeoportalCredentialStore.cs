using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models;
using GeoAPP.Models.Geoportale;

namespace GeoAPP.Services.Geoportale;

/// <summary>
/// Poświadczenia geoportali powiatowych w AppSettings (wzorzec NetworkApiKey) — bez hardcode.
/// </summary>
public static class PowiatGeoportalCredentialStore
{
    public static PowiatPortalCredential Get(string portalId)
    {
        if (string.IsNullOrWhiteSpace(portalId))
            return new PowiatPortalCredential();
        AppSettings s = SettingsManager.LoadSettings();
        EnsureList(s);
        var found = s.PowiatPortalCredentials
            .FirstOrDefault(c => c.PortalId.Equals(portalId, StringComparison.OrdinalIgnoreCase));
        return found is null
            ? new PowiatPortalCredential { PortalId = portalId }
            : Clone(found);
    }

    public static void Save(PowiatPortalCredential credential)
    {
        if (string.IsNullOrWhiteSpace(credential.PortalId))
            throw new ArgumentException("PortalId jest wymagane.", nameof(credential));
        AppSettings s = SettingsManager.LoadSettings();
        EnsureList(s);
        int idx = s.PowiatPortalCredentials.FindIndex(c =>
            c.PortalId.Equals(credential.PortalId, StringComparison.OrdinalIgnoreCase));
        var copy = Clone(credential);
        if (idx >= 0) s.PowiatPortalCredentials[idx] = copy;
        else s.PowiatPortalCredentials.Add(copy);
        SettingsManager.SaveSettings(s);
    }

    public static bool HasUsableAuth(PowiatGeoportalEntry entry, PowiatPortalCredential? cred = null)
    {
        cred ??= Get(entry.Id);
        return entry.AuthMode switch
        {
            PowiatAuthMode.None => true,
            PowiatAuthMode.ApiKey => !string.IsNullOrWhiteSpace(cred.ApiKey)
                                     || !string.IsNullOrWhiteSpace(SettingsManager.LoadSettings().NetworkApiKey),
            PowiatAuthMode.BasicLogin => !string.IsNullOrWhiteSpace(cred.Username)
                                         && !string.IsNullOrWhiteSpace(cred.PasswordOrToken),
            _ => false
        };
    }

    /// <summary>Klucz API: portal → NetworkApiKey (fallback jak Usługi WFS).</summary>
    public static string? ResolveApiKey(PowiatGeoportalEntry entry, PowiatPortalCredential? cred = null)
    {
        cred ??= Get(entry.Id);
        if (!string.IsNullOrWhiteSpace(cred.ApiKey)) return cred.ApiKey.Trim();
        string global = SettingsManager.LoadSettings().NetworkApiKey ?? "";
        return string.IsNullOrWhiteSpace(global) ? null : global.Trim();
    }

    private static void EnsureList(AppSettings s) =>
        s.PowiatPortalCredentials ??= new List<PowiatPortalCredential>();

    private static PowiatPortalCredential Clone(PowiatPortalCredential c) => new()
    {
        PortalId = c.PortalId,
        Username = c.Username ?? "",
        PasswordOrToken = c.PasswordOrToken ?? "",
        ApiKey = c.ApiKey ?? ""
    };
}
