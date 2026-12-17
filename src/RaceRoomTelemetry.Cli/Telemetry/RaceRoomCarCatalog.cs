using System.Reflection;
using System.Text.Json;

namespace RaceRoomTelemetry.Cli.Telemetry;

internal static class RaceRoomCarCatalog
{
    private static readonly Lazy<IReadOnlyDictionary<int, string>> Cars = new(LoadCars);

    public static string GetCarName(int? carModelId)
    {
        if (carModelId is not { } id)
        {
            return "Unknown";
        }

        return Cars.Value.TryGetValue(id, out var name) ? name : $"Unknown model {id}";
    }

    private static IReadOnlyDictionary<int, string> LoadCars()
    {
        const string resourceName = "RaceRoomTelemetry.Cli.Telemetry.r3e-car-names.json";
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
                           ?? throw new InvalidDataException($"Embedded car catalog not found: {resourceName}");
        using var document = JsonDocument.Parse(stream);
        var cars = new Dictionary<int, string>();
        foreach (var car in document.RootElement.EnumerateObject())
        {
            if (!int.TryParse(car.Name, out var id))
            {
                throw new InvalidDataException($"Invalid car model ID in catalog: {car.Name}");
            }

            cars.Add(id, car.Value.GetProperty("name").GetString()
                         ?? throw new InvalidDataException($"Car model {id} has no name."));
        }

        return cars;
    }
}
