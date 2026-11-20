using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.Repositories;

namespace FulfilDesk.Web.Services;

// UseEphemeralDataProtectionProvider replaces the payload provider, but ASP.NET's
// separate hosted key-ring warm-up still runs. Keep that unused ring in memory too,
// rather than reading/writing the workstation's or container user's default ring.
public sealed class MemoryKeyRepository : IXmlRepository
{
    private readonly List<XElement> elements = [];
    private readonly object sync = new();
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        lock (sync) return elements.Select(x => new XElement(x)).ToArray();
    }
    public void StoreElement(XElement element, string friendlyName)
    {
        lock (sync) elements.Add(new XElement(element));
    }
}
