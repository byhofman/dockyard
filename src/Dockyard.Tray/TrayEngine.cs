namespace Dockyard.Tray;

sealed record TrayEngine(string Id, string Name, bool Running, bool Active, bool Available);
