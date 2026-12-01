namespace Dockyard.Agent;

sealed record ServiceContainer(string Name, string Image, string[] Command, string[] Binds);
