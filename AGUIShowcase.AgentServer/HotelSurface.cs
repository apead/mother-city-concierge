using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using AGUI.Abstractions;

namespace AGUIShowcase.AgentServer;

/// <summary>
/// Builds the hotel picker as an A2UI v0.9 surface. The layout is authored here (the "fixed schema"
/// pattern): basic catalog components (Column, Row, Card, Text, Button) plus one app-specific
/// component, <c>StarRating</c>, which the Blazor app registers in its catalog. The agent only
/// chooses the city; the hotel data and the layout come from this code.
/// </summary>
internal static class HotelSurface
{
    public const string Version = "v0.9";
    public const string CatalogId = "urn:mother-city-concierge:a2ui-catalog:v1";
    public const string ActivityType = "a2ui-surface";
    public const string OperationsKey = "a2ui_operations";

    /// <summary>
    /// A new surface id per search, so searching the same city twice shows a fresh set of cards at
    /// the bottom of the chat instead of repainting the earlier set further up.
    /// </summary>
    public static string NewSurfaceId(string city) =>
        $"hotels-{city.Trim().ToLowerInvariant().Replace(' ', '-')}-{Guid.NewGuid().ToString("N")[..6]}";

    /// <summary>All operations needed to (re)paint the surface: createSurface, updateComponents, updateDataModel.</summary>
    public static JsonArray BuildOperations(string city, string surfaceId, string? chosenHotel = null)
    {
        var hotels = new JsonArray();
        foreach (var h in Hotels.For(city))
        {
            var chosen = string.Equals(h.Name, chosenHotel, StringComparison.OrdinalIgnoreCase);
            hotels.Add(new JsonObject
            {
                ["name"] = h.Name,
                ["area"] = $"{h.Emoji}  {h.Area}",
                ["tagline"] = h.Tagline,
                ["rating"] = h.Rating,
                ["pricePerNight"] = h.PricePerNight,
                ["priceLabel"] = $"{Money.Format(h.PricePerNight)} / night",
                ["buttonLabel"] = chosen ? "✓ Chosen" : "Choose",
            });
        }

        var title = chosenHotel is null ? $"Places to stay in {Title(city)}" : $"Places to stay in {Title(city)} · you picked {chosenHotel}";

        return
        [
            new JsonObject { ["version"] = Version, ["createSurface"] = new JsonObject { ["surfaceId"] = surfaceId, ["catalogId"] = CatalogId } },
            new JsonObject { ["version"] = Version, ["updateComponents"] = new JsonObject { ["surfaceId"] = surfaceId, ["components"] = Components() } },
            new JsonObject
            {
                ["version"] = Version,
                ["updateDataModel"] = new JsonObject
                {
                    ["surfaceId"] = surfaceId,
                    ["path"] = "/",
                    ["value"] = new JsonObject { ["title"] = title, ["city"] = Title(city), ["hotels"] = hotels },
                },
            },
        ];
    }

    /// <summary>The tool result: <c>{ "a2ui_operations": [...] }</c>, the envelope every AG-UI A2UI client understands.</summary>
    public static string BuildEnvelope(string city, string surfaceId, string? chosenHotel = null) =>
        new JsonObject { [OperationsKey] = BuildOperations(city, surfaceId, chosenHotel) }.ToJsonString();

    /// <summary>
    /// The AG-UI event that paints the surface: ACTIVITY_SNAPSHOT with activityType "a2ui-surface",
    /// the same wire shape the TypeScript A2UI middleware emits. The message id is stable per surface,
    /// so a repaint (after a choice) replaces that surface in place.
    /// </summary>
    public static ActivitySnapshotEvent ToActivity(string surfaceId, string envelopeJson) => new()
    {
        MessageId = "a2ui-surface-" + surfaceId,
        ActivityType = ActivityType,
        Content = JsonDocument.Parse(envelopeJson).RootElement.Clone(),
        Replace = true,
    };

    /// <summary>Reads the surface id and city back out of an operations envelope (a search_hotels result).</summary>
    public static bool TryReadEnvelope(object? toolResult, out string surfaceId, out string city, out string envelopeJson)
    {
        surfaceId = city = envelopeJson = "";
        try
        {
            var text = toolResult switch
            {
                JsonElement { ValueKind: JsonValueKind.String } s => s.GetString(),
                JsonElement e => e.GetRawText(),
                string s => s,
                _ => null,
            };

            if (text is null || JsonNode.Parse(text)?[OperationsKey] is not JsonArray ops)
            {
                return false;
            }

            surfaceId = ops.Select(o => o?["createSurface"]?["surfaceId"]?.GetValue<string>()).FirstOrDefault(s => s is not null) ?? "";
            city = ops.Select(o => o?["updateDataModel"]?["value"]?["city"]?.GetValue<string>()).FirstOrDefault(c => c is not null) ?? "";
            envelopeJson = text;
            return surfaceId.Length > 0;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static JsonArray Components() =>
    [
        Node("root", "Column", new() { ["children"] = new JsonArray("title", "disclaimer", "hotel-list"), ["gap"] = 12 }),
        Node("title", "Text", new() { ["text"] = Bind("/title"), ["variant"] = "h4" }),
        Node("disclaimer", "Text", new() { ["text"] = "Demo only: prices and ratings are illustrative, not live. Other cities use fictional hotels; no booking is made.", ["variant"] = "caption" }),

        // Template children: one "hotel-card" per item of /hotels, each scoped to its item so the
        // relative paths below ("name", "priceLabel", ...) bind to that hotel.
        Node("hotel-list", "Row", new() { ["children"] = new JsonObject { ["componentId"] = "hotel-card", ["path"] = "/hotels" }, ["gap"] = 12 }),
        Node("hotel-card", "Card", new() { ["child"] = "hotel-body" }),
        Node("hotel-body", "Column", new() { ["children"] = new JsonArray("hotel-name", "hotel-area", "hotel-rating", "hotel-tagline", "hotel-footer"), ["gap"] = 6 }),
        Node("hotel-name", "Text", new() { ["text"] = Bind("name"), ["variant"] = "h5" }),
        Node("hotel-area", "Text", new() { ["text"] = Bind("area"), ["variant"] = "caption" }),
        Node("hotel-rating", "StarRating", new() { ["value"] = Bind("rating") }),
        Node("hotel-tagline", "Text", new() { ["text"] = Bind("tagline") }),
        Node("hotel-footer", "Row", new() { ["children"] = new JsonArray("hotel-price", "hotel-choose"), ["justify"] = "spaceBetween", ["align"] = "center" }),
        Node("hotel-price", "Text", new() { ["text"] = Bind("priceLabel"), ["variant"] = "h5" }),
        Node("hotel-choose", "Button", new()
        {
            ["child"] = "hotel-choose-label",
            ["variant"] = "primary",
            ["action"] = new JsonObject
            {
                ["event"] = new JsonObject
                {
                    ["name"] = "choose_hotel",
                    // Resolved by the renderer at click time from the clicked card's data.
                    ["context"] = new JsonObject
                    {
                        ["hotelName"] = Bind("name"),
                        ["pricePerNight"] = Bind("pricePerNight"),
                        ["city"] = Bind("/city"),
                    },
                },
            },
        }),
        Node("hotel-choose-label", "Text", new() { ["text"] = Bind("buttonLabel") }),
    ];

    private static JsonObject Node(string id, string component, JsonObject props)
    {
        var node = new JsonObject { ["id"] = id, ["component"] = component };
        foreach (var (key, value) in props.ToList())
        {
            props.Remove(key);
            node[key] = value;
        }

        return node;
    }

    private static JsonObject Bind(string path) => new() { ["path"] = path };

    private static string Title(string city) => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(city.Trim().ToLowerInvariant());
}

internal sealed record HotelOption(string Name, string Area, string Tagline, double Rating, decimal PricePerNight, string Emoji);

/// <summary>Canned hotel inventory (prices in ZAR per night) so the demo runs offline.</summary>
internal static class Hotels
{
    private static readonly Dictionary<string, HotelOption[]> s_byCity = new(StringComparer.OrdinalIgnoreCase)
    {
        // Hotel names are real; prices and ratings are illustrative demo data.
        ["Cape Town"] =
        [
            new("Southern Sun Waterfront Cape Town", "Foreshore", "Hotel on the Foreshore near the CTICC.", 4.4, 1950m, "🏙️"),
            new("Taj Cape Town", "City Bowl", "Hotel on Wale Street in the city centre.", 4.6, 2900m, "🏛️"),
            new("The Table Bay Hotel", "V&A Waterfront", "Hotel at the V&A Waterfront.", 4.7, 3800m, "⚓"),
            new("Belmond Mount Nelson Hotel", "Gardens", "Hotel in the Gardens suburb below Table Mountain.", 4.8, 5400m, "🌸"),
            new("The Twelve Apostles Hotel and Spa", "Camps Bay", "Hotel on the coast road near Camps Bay.", 4.9, 6200m, "🌊"),
        ],
        ["Durban"] =
        [
            new("Garden Court Marine Parade", "South Beach", "Hotel on the Golden Mile.", 4.4, 1450m, "🏄"),
            new("Southern Sun Elangeni & Maharani", "North Beach", "Hotel on Durban's beachfront.", 4.6, 1850m, "🌊"),
            new("The Oyster Box", "Umhlanga", "Hotel in the Durban metropolitan area.", 4.9, 3600m, "🌴"),
            new("The Royal Hotel", "Durban Central", "Hotel on Anton Lembede Street.", 4.5, 2100m, "🏨"),
            new("The Riverside Hotel & Spa", "Durban North", "Hotel on Kenneth Kaunda Road.", 4.3, 1950m, "🌿"),
        ],
        ["Lisbon"] =
        [
            new("Hotel Borges Chiado", "Chiado", "Hotel on Rua Garrett.", 4.4, 2450m, "🏛️"),
            new("NH Collection Lisboa Liberdade", "Avenida da Liberdade", "Hotel on Lisbon's central avenue.", 4.5, 2900m, "🌿"),
            new("Sofitel Lisbon Liberdade", "Avenida da Liberdade", "Hotel near Avenida metro station.", 4.7, 4200m, "✨"),
            new("Tivoli Avenida Liberdade Lisboa", "Avenida da Liberdade", "Hotel on Avenida da Liberdade.", 4.8, 4600m, "🌆"),
            new("Olissippo Lapa Palace", "Lapa", "Hotel on Rua do Pau de Bandeira.", 4.9, 5200m, "🌴"),
        ],
        ["Tokyo"] =
        [
            new("Keio Plaza Hotel", "Shinjuku", "Hotel in Tokyo's Shinjuku district.", 4.4, 2700m, "🌃"),
            new("Imperial Hotel, Tokyo", "Chiyoda", "Hotel in central Tokyo.", 4.8, 3900m, "🏯"),
            new("The Peninsula Tokyo", "Chiyoda", "Hotel in central Tokyo.", 4.9, 6800m, "🏙️"),
            new("Palace Hotel Tokyo", "Chiyoda", "Hotel in central Tokyo.", 4.8, 5900m, "🌸"),
            new("Grand Prince Hotel Takanawa", "Minato", "Hotel in Tokyo's Takanawa area.", 4.5, 3400m, "🌿"),
        ],
        ["Seattle"] =
        [
            new("The Edgewater", "Waterfront", "Hotel on Seattle's waterfront.", 4.5, 3400m, "🌊"),
            new("Mayflower Park Hotel", "Downtown", "Hotel in downtown Seattle.", 4.4, 2600m, "☕"),
            new("Fairmont Olympic Hotel", "Downtown", "Hotel in downtown Seattle.", 4.8, 4700m, "✨"),
            new("Grand Hyatt Seattle", "Downtown", "Hotel in downtown Seattle.", 4.6, 3900m, "🏙️"),
            new("Sheraton Grand Seattle", "Downtown", "Hotel in downtown Seattle.", 4.5, 3600m, "🌲"),
        ],
        ["Paris"] =
        [
            new("Hôtel Lutetia", "Saint-Germain-des-Prés", "Hotel on the Left Bank.", 4.7, 5100m, "🎨"),
            new("Hôtel de Crillon", "Place de la Concorde", "Hotel in central Paris.", 4.8, 6200m, "🏛️"),
            new("Ritz Paris", "Place Vendôme", "Hotel on Place Vendôme.", 4.9, 7200m, "✨"),
            new("Le Bristol Paris", "Rue du Faubourg Saint-Honoré", "Hotel in central Paris.", 4.8, 6800m, "🌿"),
            new("Hôtel Costes", "Rue Saint-Honoré", "Hotel in central Paris.", 4.5, 4800m, "🗼"),
        ],
    };

    public static IReadOnlyList<HotelOption> For(string city)
    {
        if (s_byCity.TryGetValue(city.Trim(), out var known))
        {
            return known;
        }

        var name = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(city.Trim().ToLowerInvariant());
        return
        [
            new($"{name} Central", "City centre", "Smart rooms in the middle of it all.", 4.4, 2300m, "🏨"),
            new($"The {name} Garden House", "Old town", "Quiet guesthouse with a leafy courtyard.", 4.6, 2900m, "🌿"),
            new($"Grand {name}", "Waterfront", "Landmark hotel with a spa and views.", 4.8, 5200m, "✨"),
        ];
    }
}
