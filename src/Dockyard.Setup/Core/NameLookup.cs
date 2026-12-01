using System.Net;

namespace Dockyard.Core;

readonly record struct NameLookup(NameOutcome Outcome, IReadOnlyList<IPAddress> Addresses, string? Zone);
