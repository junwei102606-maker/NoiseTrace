using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.Engine;

/// <summary>
/// A device drawing with suggested measuring positions. Coordinates are 0..1 with y downwards. Towers are seen from the side
/// with the front at x = 0, laptops from above with the hinge at y = 0. All positions are outside the case.
/// </summary>
/// <param name="Id">Stored with the session.</param>
/// <param name="Width">Width of the drawing's coordinate system.</param>
/// <param name="Height">Height of the drawing's coordinate system.</param>
/// <param name="Outline">Closed outline as SVG path data.</param>
/// <param name="Details">Inner lines as SVG path data, or null.</param>
/// <param name="Positions">Suggested positions.</param>
public sealed record MapLayout(string Id, double Width, double Height, string Outline, string? Details, IReadOnlyList<MapPosition> Positions)
{
    public LocalizedText Name => new($"engine.layout.{Id}");

    private static MapPosition At(string id, double x, double y) => new() { Id = id, Label = new LocalizedText($"engine.position.{id}"), X = x, Y = y };

    public static IReadOnlyList<MapLayout> BuiltIn { get; } =
    [
        new("tower", 420, 460, "M10 0H410A10 10 0 0 1 420 10V450A10 10 0 0 1 410 460H10A10 10 0 0 1 0 450V10A10 10 0 0 1 10 0Z",
            // front intake, top vents, rear fan, cooler, graphics card, power supply compartment
            "M26 30V360 M44 30V360 M120 16H330 M345 60A45 45 0 1 0 345.1 60 M190 90H290V190H190Z M110 250H392V300H110Z M0 375H420 M270 395H400V440H270Z",
            [At("front", 0.04, 0.45), At("top", 0.5, 0.03), At("rear", 0.96, 0.23), At("side", 0.24, 0.62), At("cpu", 0.57, 0.31), At("gpu", 0.6, 0.6), At("psu", 0.8, 0.9)]),
        new("sff", 460, 300, "M10 0H450A10 10 0 0 1 460 10V290A10 10 0 0 1 450 300H10A10 10 0 0 1 0 290V10A10 10 0 0 1 10 0Z",
            "M24 24V276 M60 40H190V130H60Z M60 170H430V250H60Z M240 40H430V130H240Z",
            [At("front", 0.04, 0.5), At("top", 0.5, 0.04), At("rear", 0.96, 0.5), At("side", 0.5, 0.48), At("cpu", 0.27, 0.28), At("gpu", 0.53, 0.7), At("psu", 0.73, 0.28)]),
        new("laptop", 460, 310, "M14 0H446A14 14 0 0 1 460 14V296A14 14 0 0 1 446 310H14A14 14 0 0 1 0 296V14A14 14 0 0 1 14 0Z",
            "M30 14H200 M260 14H430 M34 40H426V170H34Z M150 200H310V288H150Z",
            [At("hingeLeft", 0.15, 0.05), At("hingeRight", 0.85, 0.05), At("keyboard", 0.5, 0.36), At("left", 0.03, 0.5), At("right", 0.97, 0.5), At("frontEdge", 0.5, 0.95), At("charger", 0.97, 0.15)]),
        new("custom", 420, 320, "M6 0H414A6 6 0 0 1 420 6V314A6 6 0 0 1 414 320H6A6 6 0 0 1 0 314V6A6 6 0 0 1 6 0Z", null, []),
    ];

    public static MapLayout Get(string id) => BuiltIn.FirstOrDefault(l => l.Id == id) ?? BuiltIn[^1];
}
