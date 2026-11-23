using System.Globalization;
using System.Text.RegularExpressions;
using FulfilDesk.Web.Domain;
using FulfilDesk.Web.Integrations;

namespace FulfilDesk.Web.Demo;

public static class DemoHosting
{
    public static bool IsEnabled(IConfiguration configuration)
    {
        var demo = configuration["FulfilDesk:Mode"] switch
        {
            null or "Operational" => false,
            "PortfolioDemo" => true,
            _ => throw new DeskException("FulfilDesk:Mode must be Operational or PortfolioDemo.")
        };
        if (configuration["RENDER"] == "true" && !demo)
            throw new DeskException("Only PortfolioDemo mode may run on Render. Operational mode must remain local.");
        return demo;
    }

    public static (Uri Listener, Uri Origin) Validate(IConfiguration configuration)
    {
        if (configuration.GetSection("FulfilDesk").GetChildren().Any(x => x.Key is not ("Mode" or "DemoPublicUrl")))
            throw new DeskException("Demo mode rejects operational configuration, including source URLs, tokens and DataDirectory.");
        var render = configuration["RENDER"] == "true";
        var portText = configuration["PORT"] ?? "10000";
        if (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out var port) ||
            port is < 1 or > 65535 or 18012 or 18013 or 19099)
            throw new DeskException("Demo PORT must be a valid, non-reserved port.");
        var wildcard = $"http://0.0.0.0:{port}";
        var listenText = configuration["urls"] ?? (render ? wildcard : "http://127.0.0.1:5091");
        var listener = listenText == wildcard ? new Uri(wildcard + "/") : NetworkBoundary.BaseUrl(listenText);
        if (render && listener.Host != "0.0.0.0")
            throw new DeskException("The Render demo must bind to 0.0.0.0 at PORT.");
        var publicText = render ? configuration["RENDER_EXTERNAL_URL"] : configuration["FulfilDesk:DemoPublicUrl"];
        if (publicText == null && listener.Host == "0.0.0.0")
            throw new DeskException("A public demo origin is required for a container listener.");
        var origin = PublicOrigin(publicText ?? listener.AbsoluteUri);
        if (render && (origin.Scheme != "https" ||
            !Regex.IsMatch(origin.Host, @"\A[a-z0-9](?:[a-z0-9-]*[a-z0-9])?\.onrender\.com\z", RegexOptions.CultureInvariant)))
            throw new DeskException("Render demo requires its exact HTTPS onrender.com origin.");
        return (listener, origin);
    }

    public static Uri PublicOrigin(string value)
    {
        if (Regex.IsMatch(value, @"\Ahttps://[a-z0-9](?:[a-z0-9.-]*[a-z0-9])?/?\z", RegexOptions.CultureInvariant) &&
            Uri.TryCreate(value, UriKind.Absolute, out var uri) && Uri.CheckHostName(uri.Host) == UriHostNameType.Dns &&
            uri.UserInfo.Length == 0 && uri.IsDefaultPort && uri.AbsolutePath == "/" && uri.Query.Length == 0 && uri.Fragment.Length == 0)
            return new Uri(uri.GetLeftPart(UriPartial.Authority) + "/");
        return NetworkBoundary.BaseUrl(value); // Plain HTTP is allowed only for an explicit local preview.
    }
}
