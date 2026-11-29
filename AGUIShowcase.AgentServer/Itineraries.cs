using System.Globalization;

namespace AGUIShowcase.AgentServer;

/// <summary>Canned itineraries used by the offline scripted model.</summary>
internal static class Itineraries
{
    // Per-person, per-day budgets in South African rand (ZAR).
    private static readonly Dictionary<string, (decimal PerPersonPerDay, string Summary, (string Title, string[] Activities)[] Days)> s_known =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["Cape Town"] = (3200m, "Table Mountain, two oceans, penguins and the Winelands.",
            [
                ("Table Mountain & the Waterfront", ["Cableway up Table Mountain in the morning", "Lunch at the V&A Waterfront", "Sunset from Signal Hill"]),
                ("Cape Point & penguins", ["Drive along Chapman's Peak", "Cape Point and the Cape of Good Hope", "African penguins at Boulders Beach"]),
                ("History & the Bo-Kaap", ["Ferry to Robben Island", "Walk the colourful streets of the Bo-Kaap", "Cape Malay cooking experience"]),
                ("Winelands", ["Day trip to Stellenbosch", "Wine tasting in Franschhoek", "Farm lunch among the vineyards"]),
                ("Gardens & beaches", ["Kirstenbosch National Botanical Garden", "Tree canopy walkway (the Boomslang)", "Sundowners on Camps Bay beach"]),
            ]),
            ["Durban"] = (2600m, "Warm Indian Ocean surf, bunny chow and the Golden Mile.",
            [
                ("Golden Mile & beachfront", ["Sunrise walk along the Golden Mile promenade", "Surf lesson at Addington Beach", "Sundowners at the Durban Point waterfront"]),
                ("uShaka & the harbour", ["uShaka Marine World and Wet 'n Wild", "Harbour boat cruise", "Seafood dinner at Wilson's Wharf"]),
                ("City flavours", ["Bunny chow tasting in Grey Street", "Victoria Street Market spices", "Moses Mabhida Stadium SkyCar at sunset"]),
                ("Valley of 1000 Hills", ["Scenic drive to the Valley of 1000 Hills", "Zulu cultural village visit", "Farm stall lunch with a view"]),
                ("Umhlanga day", ["Umhlanga lighthouse and pier", "Beach afternoon at Umhlanga Rocks", "Cocktails on the Umhlanga promenade"]),
            ]),
            ["Lisbon"] = (4300m, "Hills, tiles, pastel de nata and Atlantic sunsets.",
            [
                ("Alfama & the castle", ["Ride historic Tram 28 up the hill", "Explore São Jorge Castle", "Fado dinner in Alfama"]),
                ("Belém by the river", ["Pastéis de Belém for breakfast", "Jerónimos Monastery", "Sunset at Belém Tower", "Seafood at Time Out Market"]),
                ("Sintra day trip", ["Train to Sintra", "Pena Palace gardens", "Quinta da Regaleira's initiation well"]),
                ("LX Factory & Bairro Alto", ["Brunch at LX Factory", "Pink Street bars", "Miradouro de Santa Catarina at dusk"]),
                ("Cascais coast", ["Coastal train to Cascais", "Boca do Inferno cliffs", "Beach afternoon"]),
            ]),
            ["Tokyo"] = (5800m, "Neon nights, quiet shrines and the best food on the planet.",
            [
                ("Shibuya & Harajuku", ["Shibuya Crossing at rush hour", "Meiji Jingu shrine walk", "Takeshita Street snacks"]),
                ("Old Tokyo", ["Senso-ji at sunrise", "Yanaka Ginza stroll", "Ueno Park & museums"]),
                ("Food & markets", ["Tsukiji Outer Market breakfast", "teamLab Planets", "Izakaya crawl in Yurakucho"]),
                ("Day trip to Nikko", ["Toshogu Shrine", "Kegon Falls", "Onsen soak"]),
                ("Akihabara & Shinjuku", ["Akihabara retro arcades", "Shinjuku Gyoen garden", "Golden Gai at night"]),
            ]),
            ["Seattle"] = (5400m, "Coffee, ferries, mountains — and the home of .NET.",
            [
                ("Downtown classics", ["Pike Place Market & the first Starbucks", "Seattle Art Museum", "Space Needle at sunset"]),
                ("Water & islands", ["Ferry to Bainbridge Island", "Waterfront walk", "Fish & chips at Ivar's"]),
                ("Tech day", ["Microsoft Visitor Center in Redmond", "Museum of Pop Culture", "Fremont Troll"]),
                ("Mountains", ["Day trip to Mount Rainier", "Paradise wildflower trails", "Dinner in Capitol Hill"]),
            ]),
            ["Paris"] = (5600m, "Boulangeries at dawn, museums by day, the Seine by night.",
            [
                ("Icons", ["Eiffel Tower early entry", "Seine river cruise", "Dinner in Saint-Germain"]),
                ("Art day", ["Louvre highlights", "Tuileries Garden", "Musée d'Orsay at night"]),
                ("Montmartre", ["Sacré-Cœur at sunrise", "Place du Tertre artists", "Wine bar in Pigalle"]),
                ("Le Marais", ["Falafel on Rue des Rosiers", "Picasso Museum", "Place des Vosges picnic"]),
            ]),
        };

    public static IEnumerable<string> KnownCities => s_known.Keys;

    public static TripState Build(string city, int days, int travelers)
    {
        var name = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(city.Trim().ToLowerInvariant());
        var (perDay, summary, templates) = s_known.TryGetValue(name, out var known)
            ? known
            : (5000m, $"A {days}-day taste of {name}.",
               new (string, string[])[]
               {
                   ("Arrival & old town", [$"Walking tour of central {name}", "Local market lunch", "Sunset viewpoint"]),
                   ("Museums & food", ["Top-rated museum", "Street-food tasting", "Live music"]),
                   ("Day trip", ["Countryside excursion", "Scenic hike", "Farm-to-table dinner"]),
                   ("Slow day", ["Café hopping", "Park picnic", "Rooftop drinks"]),
               });

        return new TripState
        {
            Destination = name,
            Summary = summary,
            Travelers = travelers,
            EstimatedBudget = perDay * travelers * days,
            Days =
            [
                .. Enumerable.Range(0, days).Select(i =>
                {
                    var (title, activities) = templates[i % templates.Length];
                    return new TripDay
                    {
                        Day = i + 1,
                        Title = i < templates.Length ? title : $"{title} (encore)",
                        Activities = [.. activities],
                    };
                }),
            ],
        };
    }
}
