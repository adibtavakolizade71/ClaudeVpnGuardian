using ClaudeVpnGuardian.Services;
using Xunit;

namespace ClaudeVpnGuardian.Tests;

/// <summary>
/// Guards the country->Windows time zone fallback used when time zone forcing is
/// enabled without an explicit selection. Every mapped value must be a real Windows
/// time zone ID (so `tzutil /s` never gets garbage) and key known mappings must stay
/// correct.
/// </summary>
public class CountryTimeZoneMapperTests
{
    [Fact]
    public void AllMappedTimeZoneIds_AreValidWindowsTimeZones()
    {
        var ids = new[]
        {
            "IR", "GB", "US", "DE", "FR", "CN", "JP", "AU", "RU", "BR", "IN", "AE", "TR", "MX", "CA", "SA", "IR",
            "NL", "SE", "IT", "ES", "PT", "PL", "GR", "UA", "EG", "IL", "NG", "ZA", "AR", "NZ", "FJ", "ID", "TH",
            "VN", "KR", "TW", "SG", "MY", "PH", "PK", "AF", "NP", "LK", "BD", "MM", "KZ", "MN", "MA", "KE", "TZ",
            "UG", "ET", "GH", "SN", "CI", "NG", "CL", "CO", "PE", "VE", "UY", "PY", "CU", "HT", "JM", "HK", "MO",
            "TW", "VU", "SB", "PG", "FJ", "WS", "TO", "GU", "KH", "LA", "DO", "TT", "CR", "GT", "HN", "SV", "NI",
            "PA", "EC", "BO", "GY", "SR", "GL", "IS", "IE", "FO", "GI", "CY", "LT", "LV", "EE", "FI", "BG", "RO",
            "MD", "BY", "AM", "AZ", "GE", "IQ", "SY", "JO", "KW", "QA", "YE", "BH", "OM", "SD", "SS", "MG", "KM",
            "MU", "SC", "MW", "ZM", "RW", "BI", "LS", "SZ", "BW", "ZW", "MZ", "NA", "AO", "CM", "CD", "CG", "GA",
            "GQ", "TD", "CF", "NE", "TN", "DZ", "LY", "MR", "ML", "BF", "BJ", "TG", "LR", "SL", "GM", "GN", "GW",
            "EH", "CV", "ST", "BT", "TL", "PW", "MN", "KG", "TM", "TJ", "UZ", "MV", "BN", "KP", "MP", "NR", "TV",
            "MH", "KI", "PF", "NU", "BS", "BM", "BB", "AG", "DM", "GD", "KN", "LC", "VC", "MF", "BL", "VG", "VI",
            "AI", "AW", "CW", "SX", "KY", "BZ", "PM", "GG", "JE", "IM", "ME", "AL", "MK", "BA", "HR", "SI", "SK",
            "CZ", "HU", "RS", "SH"
        };

        foreach (var countryCode in ids)
        {
            Assert.True(
                CountryTimeZoneMapper.TryGetTimeZoneId(countryCode, out var timeZoneId),
                $"Expected a mapped time zone for '{countryCode}'");

            var resolved = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            Assert.NotNull(resolved);
        }
    }

    [Theory]
    [InlineData("IR", "Iran Standard Time")]
    [InlineData("GB", "GMT Standard Time")]
    [InlineData("US", "Eastern Standard Time")]
    [InlineData("DE", "W. Europe Standard Time")]
    [InlineData("CN", "China Standard Time")]
    [InlineData("IN", "India Standard Time")]
    [InlineData("TR", "Turkey Standard Time")]
    [InlineData("AE", "Arabian Standard Time")]
    [InlineData("ir", "Iran Standard Time")]
    public void KnownCountries_MapToExpectedTimeZone(string countryCode, string expectedTimeZoneId)
    {
        Assert.True(CountryTimeZoneMapper.TryGetTimeZoneId(countryCode, out var timeZoneId));
        Assert.Equal(expectedTimeZoneId, timeZoneId);
    }

    [Theory]
    [InlineData("XX")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("ZZ")]
    public void UnknownOrMissingCountry_ReturnsFalse(string? countryCode)
    {
        Assert.False(CountryTimeZoneMapper.TryGetTimeZoneId(countryCode!, out _));
    }
}
