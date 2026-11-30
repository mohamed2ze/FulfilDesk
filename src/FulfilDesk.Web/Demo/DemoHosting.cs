using System.Globalization;
using System.Text.RegularExpressions;
using FulfilDesk.Web.Domain;
using FulfilDesk.Web.Integrations;

namespace FulfilDesk.Web.Demo;

public static class DemoHosting
{
    public static bool IsVercel(IConfiguration configuration) => configuration["VERCEL"] == "1";

    public static string? ProductionDeploymentHost(IConfiguration configuration)
    {
        var host = configuration["VERCEL_URL"];
        return IsVercel(configuration) && configuration["VERCEL_ENV"] == "production" && IsVercelHost(host) ? host : null;
    }

    public static bool IsEnabled(IConfiguration configuration)
    {
        var demo = configuration["FulfilDesk:Mode"] switch
        {
            null or "Operational" => false,
            "PortfolioDemo" => true,
            _ => throw new DeskException("FulfilDesk:Mode must be Operational or PortfolioDemo.")
        };
        if (IsVercel(configuration) && !demo)
            throw new DeskException("Only PortfolioDemo mode may run on Vercel. Operational mode must remain local.");
        return demo;
    }

    public static (Uri Listener, Uri Origin) Validate(IConfiguration configuration)
    {
        if (configuration.GetSection("FulfilDesk").GetChildren().Any(x => x.Key is not ("Mode" or "DemoPublicUrl")))
            throw new DeskException("Demo mode rejects operational configuration, including source URLs, tokens and DataDirectory.");
        var vercel = IsVercel(configuration);
        var portText = configuration["PORT"] ?? "10000";
        if (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out var port) ||
            port is < 1 or > 65535 or 18012 or 18013 or 19099)
            throw new DeskException("Demo PORT must be a valid, non-reserved port.");
        var wildcard = $"http://0.0.0.0:{port}";
        var listenText = configuration["urls"] ?? (vercel ? wildcard : "http://127.0.0.1:5091");
        var listener = listenText == wildcard ? new Uri(wildcard + "/") : NetworkBoundary.BaseUrl(listenText);
        if (vercel && listener.Host != "0.0.0.0")
            throw new DeskException("The Vercel demo must bind to 0.0.0.0 at PORT.");
        var publicText = configuration["FulfilDesk:DemoPublicUrl"];
        if (vercel)
        {
            var host = configuration["VERCEL_PROJECT_PRODUCTION_URL"];
            if (!IsVercelHost(host))
                throw new DeskException("Vercel demo requires its assigned vercel.app production hostname.");
            publicText = "https://" + host;
        }
        if (publicText == null && listener.Host == "0.0.0.0")
            throw new DeskException("A public demo origin is required for a container listener.");
        return (listener, PublicOrigin(publicText ?? listener.AbsoluteUri));
    }

    private static bool IsVercelHost(string? host) => host != null &&
        Regex.IsMatch(host, @"\A[a-z0-9](?:[a-z0-9-]*[a-z0-9])?\.vercel\.app\z", RegexOptions.CultureInvariant);

    public static Uri PublicOrigin(string value)
    {
        if (Regex.IsMatch(value, @"\Ahttps://[a-z0-9](?:[a-z0-9.-]*[a-z0-9])?/?\z", RegexOptions.CultureInvariant) &&
            Uri.TryCreate(value, UriKind.Absolute, out var uri) && Uri.CheckHostName(uri.Host) == UriHostNameType.Dns &&
            uri.UserInfo.Length == 0 && uri.IsDefaultPort && uri.AbsolutePath == "/" && uri.Query.Length == 0 && uri.Fragment.Length == 0)
            return new Uri(uri.GetLeftPart(UriPartial.Authority) + "/");
        return NetworkBoundary.BaseUrl(value); // Plain HTTP is allowed only for an explicit local preview.
    }
}
