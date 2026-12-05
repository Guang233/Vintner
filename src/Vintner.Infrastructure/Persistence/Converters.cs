using System.Text.Json;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Vintner.Core.Launching;

namespace Vintner.Infrastructure.Persistence;

/// <summary>
/// Stores <see cref="DateTimeOffset"/> as Unix milliseconds (UTC) so SQLite can sort
/// and compare it (docs/03-data-model.md §5).
/// </summary>
internal sealed class UnixMillisecondsConverter() : ValueConverter<DateTimeOffset, long>(
    v => v.ToUnixTimeMilliseconds(),
    v => DateTimeOffset.FromUnixTimeMilliseconds(v));

/// <summary>Stores <see cref="LaunchSettings"/> as a JSON column.</summary>
internal sealed class LaunchSettingsJsonConverter() : ValueConverter<LaunchSettings, string>(
    v => JsonSerializer.Serialize(v, JsonOptions.Default),
    v => Deserialize(v))
{
    private static LaunchSettings Deserialize(string json) =>
        string.IsNullOrWhiteSpace(json) ? new LaunchSettings() : JsonSerializer.Deserialize<LaunchSettings>(json, JsonOptions.Default) ?? new LaunchSettings();
}

internal sealed class LaunchSettingsComparer() : ValueComparer<LaunchSettings>(
    (a, b) => object.Equals(a, b),
    v => v.GetHashCode(),
    v => JsonSerializer.Deserialize<LaunchSettings>(JsonSerializer.Serialize(v, JsonOptions.Default), JsonOptions.Default)!);

internal static class JsonOptions
{
    public static readonly JsonSerializerOptions Default = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };
}

/// <summary>Stores any JSON-serializable value (lists, small records) in a text column.</summary>
internal sealed class JsonColumnConverter<T>() : ValueConverter<T, string>(
    v => JsonSerializer.Serialize(v, JsonOptions.Default),
    v => JsonSerializer.Deserialize<T>(v, JsonOptions.Default)!);

/// <summary>Compares JSON column values by their serialized form (snapshot copies are deep).</summary>
internal sealed class JsonColumnComparer<T>() : ValueComparer<T>(
    (a, b) => JsonSerializer.Serialize(a, JsonOptions.Default) == JsonSerializer.Serialize(b, JsonOptions.Default),
    v => JsonSerializer.Serialize(v, JsonOptions.Default).GetHashCode(StringComparison.Ordinal),
    v => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(v, JsonOptions.Default), JsonOptions.Default)!);
