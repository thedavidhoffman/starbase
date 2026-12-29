using Starbase.Plugin;

internal static class LandingPageChecks
{
    internal static async Task Run(HttpClient client)
    {
        var assembly = typeof(Plugin).Assembly;
        using var landing = assembly.GetManifestResourceStream("Starbase.Plugin.Pages.starbase.html")
            ?? throw new Exception("Starbase landing page missing from plugin assembly");
        using var reader = new StreamReader(landing);
        string html = await reader.ReadToEndAsync();
        if (!html.Contains("href=\"#/configurationpage?name=starbase-dvd-player\""))
            throw new Exception("DVD Player card must open the existing DVD configuration page");

        foreach (string destination in new[] {
            "https://github.com/thedavidhoffman/starbase",
            "https://channelstore.roku.com/details/872d97aa0ce8da71a95734f7df45ca30:6de06d71e5e967932ed056d6292bd1ce/starfin",
            "https://starfin-tv.com/",
            "https://github.com/thedavidhoffman/starfin-roku"
        })
        {
            if (!html.Contains($"href=\"{destination}\"")) throw new Exception($"Missing landing page link to {destination}");
        }

        foreach (string name in new[] { "starbase-banner.png", "starfin-roku-card.png", "dvd-player-card.png", "enhanced-collections-card.png" })
        {
            if (!html.Contains($"data-image=\"{name}\"")) throw new Exception($"Missing landing artwork for {name}");
            using var response = await client.GetAsync("/jellyfin/Starbase/Images/" + name);
            response.EnsureSuccessStatusCode();
            var bytes = await response.Content.ReadAsByteArrayAsync();
            if (response.Content.Headers.ContentType?.MediaType != "image/png" ||
                !bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
                throw new Exception($"Landing artwork did not return a PNG for {name}");
        }
        Console.WriteLine("PASS Starbase embedded landing page, banner, DVD link and feature images");
    }
}
