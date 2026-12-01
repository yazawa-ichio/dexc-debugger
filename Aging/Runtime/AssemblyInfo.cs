using System.Runtime.CompilerServices;
using Dexc.Autopilot;

// Most of the public members here are called only from definitions, which are not in the build, so stripping would
// drop them.
[assembly: AutopilotKeepAssembly("Dexc.Aging")]
[assembly: InternalsVisibleTo("Dexc.Aging.Backend.ILRuntime")]
[assembly: InternalsVisibleTo("DexcDebugger.Tests.Aging")]
[assembly: InternalsVisibleTo("DexcDebugger.Tests.AgingPlay")]
[assembly: InternalsVisibleTo("DexcDebugger.Tests.Tactics")]
