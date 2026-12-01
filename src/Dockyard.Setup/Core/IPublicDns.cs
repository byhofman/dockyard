namespace Dockyard.Core;

interface IPublicDns
{
    // Whether DNS outside Dockyard has a zone at exactly this name: an SOA or NS record of its own. Null when nobody answered.
    Task<bool?> HasZone(string domain, CancellationToken ct);
}
