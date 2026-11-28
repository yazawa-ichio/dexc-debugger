using System.Runtime.CompilerServices;
using UnityEngine.Scripting;

// Nothing refers to this assembly: it joins the others from its own start-up methods. Without this, managed stripping
// drops it whole from a Player, and the panel and the sections of the reports go with it.
[assembly: AlwaysLinkAssembly]
[assembly: InternalsVisibleTo("DexcDebugger.Tests.Bridge")]
