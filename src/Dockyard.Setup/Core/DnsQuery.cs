namespace Dockyard.Core;

readonly record struct DnsQuery(ushort Id, bool RecursionDesired, string Name, ushort Type, ushort Class, int End);
