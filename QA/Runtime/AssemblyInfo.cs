using System.Runtime.CompilerServices;
using UnityEngine.Scripting;

// A game that only starts QA from the command line never refers to this assembly. Without this, managed stripping drops
// it whole from a Player, and the start from -dexc-qa-directory goes with it.
[assembly: AlwaysLinkAssembly]
[assembly: InternalsVisibleTo("DexcDebugger.Tests.QA")]
[assembly: InternalsVisibleTo("DexcDebugger.Tests.Bridge")]
