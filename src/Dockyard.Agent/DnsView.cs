using System.Net;

namespace Dockyard.Agent;

// One place names are looked up from: its address and port in the engine's Linux, the address container names resolve
// to from there, and whether it also answers everything else from upstream (containers) or only Dockyard's zone (the host).
sealed record DnsView(string Name, IPAddress Bind, int Port, IPAddress Answer, IReadOnlyList<IPAddress> Upstreams, bool Recursive);
