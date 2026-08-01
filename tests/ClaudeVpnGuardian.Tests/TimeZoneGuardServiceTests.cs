using ClaudeVpnGuardian.Options;
using ClaudeVpnGuardian.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace ClaudeVpnGuardian.Tests;

/// <summary>
/// Pins the target-time-zone resolution contract: an explicit, valid configuration
/// selection ALWAYS wins over the VPN-country auto-detection (and over "no country
/// known yet"), the country fallback only applies when no explicit time zone is set,
/// and the feature is inert when disabled.
/// </summary>
public class TimeZoneGuardServiceTests
{
    [Fact]
    public void ExplicitSelection_WinsOverVpnCountry()
    {
        // User manually picked Iran Standard Time; VPN exits through the US.
        var service = CreateService(Enabled: true, TimeZoneId: "Iran Standard Time");

        Assert.Equal("Iran Standard Time", service.ResolveTargetTimeZoneId("US"));
    }

    [Fact]
    public void ExplicitSelection_UsedEvenWhenNoCountryKnownYet()
    {
        var service = CreateService(Enabled: true, TimeZoneId: "W. Europe Standard Time");

        Assert.Equal("W. Europe Standard Time", service.ResolveTargetTimeZoneId(null));
        Assert.Equal("W. Europe Standard Time", service.ResolveTargetTimeZoneId(string.Empty));
    }

    [Fact]
    public void NoExplicitSelection_UsesVpnCountryTimeZone()
    {
        var service = CreateService(Enabled: true, TimeZoneId: null);

        Assert.Equal("Iran Standard Time", service.ResolveTargetTimeZoneId("IR"));
        Assert.Equal("GMT Standard Time", service.ResolveTargetTimeZoneId("GB"));
    }

    [Fact]
    public void NoExplicitSelection_AndUnmappedCountry_ResolvesNull()
    {
        var service = CreateService(Enabled: true, TimeZoneId: null);

        Assert.Null(service.ResolveTargetTimeZoneId("ZZ"));
        Assert.Null(service.ResolveTargetTimeZoneId(null));
    }

    [Fact]
    public void Disabled_NeverResolvesATarget()
    {
        var service = CreateService(Enabled: false, TimeZoneId: "Iran Standard Time");

        Assert.Null(service.ResolveTargetTimeZoneId("IR"));
        Assert.Null(service.ResolveTargetTimeZoneId("US"));
        Assert.Null(service.ResolveTargetTimeZoneId(null));
    }

    private static TimeZoneGuardService CreateService(bool Enabled, string? TimeZoneId) =>
        new(
            new StaticOptionsMonitor<TimeZoneOptions>(new TimeZoneOptions
            {
                Enabled = Enabled,
                TimeZoneId = TimeZoneId ?? string.Empty
            }),
            NullLogger<TimeZoneGuardService>.Instance);

    private sealed class StaticOptionsMonitor<T> : IOptionsMonitor<T> where T : class
    {
        private readonly T _value;

        public StaticOptionsMonitor(T value) => _value = value;

        public T CurrentValue => _value;

        public T Get(string? name) => _value;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
