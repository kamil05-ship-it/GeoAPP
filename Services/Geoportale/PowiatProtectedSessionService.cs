using System;
using GeoAPP.Models.Geoportale;

namespace GeoAPP.Services.Geoportale;

/// <summary>Sesja trybu chronionego per powiat — bramka dla GML/operaty/zgłoszeń wymagających auth.</summary>
public static class PowiatProtectedSessionService
{
    private static readonly object Gate = new();
    private static PowiatProtectedSession? _current;

    public static PowiatProtectedSession? Current
    {
        get { lock (Gate) return _current is null ? null : Clone(_current); }
    }

    public static bool IsActiveFor(string? portalId)
    {
        lock (Gate)
        {
            return _current is { IsActive: true }
                   && !string.IsNullOrWhiteSpace(portalId)
                   && _current.PortalId.Equals(portalId, StringComparison.OrdinalIgnoreCase)
                   && (_current.ExpiresAt is null || _current.ExpiresAt > DateTimeOffset.Now);
        }
    }

    public static PowiatProtectedSession Start(PowiatGeoportalEntry entry, TimeSpan? ttl = null)
    {
        bool authOk = PowiatGeoportalCredentialStore.HasUsableAuth(entry);
        if (entry.RequiresProtectedMode && entry.AuthMode != PowiatAuthMode.None && !authOk)
        {
            var denied = new PowiatProtectedSession
            {
                PortalId = entry.Id,
                PortalName = entry.Name,
                StartedAt = DateTimeOffset.Now,
                IsActive = false,
                AuthConfigured = false,
                StatusMessage = "Brak poświadczeń — uzupełnij login/hasło lub klucz API w panelu (ustawienia lokalne)."
            };
            lock (Gate) _current = denied;
            return Clone(denied);
        }

        var session = new PowiatProtectedSession
        {
            PortalId = entry.Id,
            PortalName = entry.Name,
            StartedAt = DateTimeOffset.Now,
            ExpiresAt = ttl is null ? DateTimeOffset.Now.AddHours(8) : DateTimeOffset.Now.Add(ttl.Value),
            IsActive = true,
            AuthConfigured = authOk || entry.AuthMode == PowiatAuthMode.None,
            StatusMessage = entry.AuthMode == PowiatAuthMode.None
                ? "Tryb chroniony aktywny (portal bez loginu — sesja robocza)."
                : "Tryb chroniony aktywny — poświadczenia z ustawień lokalnych."
        };
        lock (Gate) _current = session;
        return Clone(session);
    }

    public static void End()
    {
        lock (Gate)
        {
            if (_current is not null)
            {
                _current.IsActive = false;
                _current.StatusMessage = "Sesja trybu chronionego zakończona.";
                _current = null;
            }
        }
    }

    public static string GateMessage(PowiatGeoportalEntry entry)
    {
        if (!entry.RequiresProtectedMode)
            return "";
        if (IsActiveFor(entry.Id))
            return "";
        return "Wymagany tryb chroniony — uruchom sesję dla tego powiatu przed akcją.";
    }

    private static PowiatProtectedSession Clone(PowiatProtectedSession s) => new()
    {
        PortalId = s.PortalId,
        PortalName = s.PortalName,
        StartedAt = s.StartedAt,
        ExpiresAt = s.ExpiresAt,
        IsActive = s.IsActive,
        AuthConfigured = s.AuthConfigured,
        StatusMessage = s.StatusMessage
    };
}
