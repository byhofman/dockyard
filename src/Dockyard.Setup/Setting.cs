using Dockyard.Core;

namespace Dockyard.Setup;

// A setting's words, with what reading it gives and what changing it does. The facade has reloaded the settings and
// checked the value before either runs.
internal sealed record Setting(SettingDefinition Definition, Func<DockyardSetup, string> Get, Func<DockyardSetup, string, IProgress<SetupProgress>, Task> Set, EngineId? Engine = null);
