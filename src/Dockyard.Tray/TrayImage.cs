namespace Dockyard.Tray;

// The icon: the engine's state as a colour, the active engine's initial when there is a choice of engines, and a dot for an update.
sealed record TrayImage(TrayLevel Level, string? Badge, bool Update);
