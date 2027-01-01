using System.Text.Json;

namespace Store.Services;

// Versioned offline administrative names only. No location data is sent to
// any provider. See docs/data/IRAN_ADDRESS_LOCATIONS.md for provenance.
public sealed record IranProvince(string Name,IReadOnlyList<string> Cities);
public static class IranAddressDirectory
{
    private sealed record DirectoryData(int SourceYear,int SourceCityRecords,int UniqueProvinceCityPairs,IReadOnlyList<IranProvince> Provinces);
    private static readonly DirectoryData Data=Load();
    private static readonly IReadOnlyDictionary<string,IReadOnlySet<string>> Lookup=Data.Provinces
        .ToDictionary(p=>p.Name,p=>(IReadOnlySet<string>)p.Cities.ToHashSet(StringComparer.Ordinal),StringComparer.Ordinal);
    public static IReadOnlyList<IranProvince> Provinces=>Data.Provinces;
    public static bool ContainsProvince(string? province)=>province is not null&&Lookup.ContainsKey(province);
    public static bool ContainsCity(string? province,string? city)=>province is not null&&city is not null&&Lookup.TryGetValue(province,out var cities)&&cities.Contains(city);

    private static DirectoryData Load()
    {
        using var stream=typeof(IranAddressDirectory).Assembly.GetManifestResourceStream("Khatoon.IranAddressLocations.json")
            ??throw new InvalidOperationException("Address directory resource is missing.");
        var data=JsonSerializer.Deserialize<DirectoryData>(stream)
            ??throw new InvalidOperationException("Address directory is invalid.");
        if(data.SourceYear!=1404||data.SourceCityRecords!=1481||data.UniqueProvinceCityPairs!=1478||
            data.Provinces.Count!=31||data.Provinces.Select(p=>p.Name).Distinct(StringComparer.Ordinal).Count()!=31||
            data.Provinces.Any(p=>string.IsNullOrWhiteSpace(p.Name)||p.Name.Length>100||p.Cities.Count==0||
                p.Cities.Any(c=>string.IsNullOrWhiteSpace(c)||c.Length>100)||p.Cities.Distinct(StringComparer.Ordinal).Count()!=p.Cities.Count)||
            data.Provinces.Sum(p=>p.Cities.Count)!=data.UniqueProvinceCityPairs)
            throw new InvalidOperationException("Address directory completeness check failed.");
        return data;
    }
}
