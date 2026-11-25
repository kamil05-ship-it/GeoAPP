using System;
using System.Globalization;
using System.Text.Json.Serialization;
using GeoAPP.Services;

namespace GeoAPP.Models;

public sealed record OperationHistoryEntry(
    string Id,
    DateTime TimestampUtc,
    string OperationType,
    string Summary,
    string Details)
{
    [JsonIgnore]
    public string OperationTypeDisplay => LocalizationService.Translate(OperationType);

    [JsonIgnore]
    public string TimestampDisplay =>
        TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture);
}
