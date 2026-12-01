using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Dexc;
using Dexc.Aging;
using UnityEditor;
using UnityEngine;

namespace DexcDebugger.Tests.Aging
{
	/// <summary>The game of these tests, as definitions see it.</summary>
	public sealed class TestAgingContext : AgingContext<TestAgingContext>
	{
		public int Stage;
		public bool Running;
		public float GuardDistance;
		public Vector2 Exit;
	}

	/// <summary>A UI root of the game of these tests.</summary>
	public sealed class TestShopRoot { }

	/// <summary>The definitions the tests load: a small game with one stage flow, a shop, and an error dialog.</summary>
	internal static class AgingTestDefinitions
	{
		public const string Source = @"
using Dexc.Aging;
using DexcDebugger.Tests.Aging;
using UnityEngine;

public sealed class StageIndex : IAgingValue<TestAgingContext, int>
{
	public bool ChangesOverTime => false;

	public int Read(TestAgingContext context) => context.Stage;
}

public sealed class ExitDirection : IAgingValue<TestAgingContext, Vector2>
{
	public bool ChangesOverTime => true;

	public Vector2 Read(TestAgingContext context) => context.Exit.normalized;
}

public sealed class Busy : IAgingValue<TestAgingContext, int>
{
	public bool ChangesOverTime => false;

	public int Read(TestAgingContext context)
	{
		var sum = 0;
		for (var index = 0; index < 500000; index++)
			sum += index & 1;
		return sum;
	}
}

public sealed class StageAdvanced
{
	public StageAdvanced(StageIndex index) =>
		Boundary = new AgingBoundary<TestAgingContext>(AgingChange<TestAgingContext>.Of(index, AgingDirection.Increase));

	public AgingBoundary<TestAgingContext> Boundary { get; }
}

public sealed class MoveToExit
{
	public MoveToExit(ExitDirection direction, StageAdvanced advanced) =>
		Operation = new AgingOperation<TestAgingContext>(
			AgingReaction<TestAgingContext>.Reaches(advanced.Boundary),
			AgingInput<TestAgingContext>.LeftStick(direction));

	public AgingOperation<TestAgingContext> Operation { get; }
}

public sealed class StageRunning : IAgingScene<TestAgingContext>
{
	private readonly MoveToExit m_MoveToExit;

	public StageRunning(MoveToExit moveToExit) => m_MoveToExit = moveToExit;

	public AgingSceneKind Kind => AgingSceneKind.RealTime;

	public AgingAction<TestAgingContext>[] Guaranteed => new[] { AgingAction<TestAgingContext>.Do(m_MoveToExit.Operation) };

	public bool IsActive(TestAgingContext context) => context.Running;

	public bool IsAccepting(TestAgingContext context) => context.Running;

	public int Variant(TestAgingContext context) => 0;
}

public sealed class ClearFirstStage : IAgingFlow<TestAgingContext>
{
	private readonly StageRunning m_Running;
	private readonly StageAdvanced m_Advanced;
	private readonly MoveToExit m_MoveToExit;

	public ClearFirstStage(StageRunning running, StageAdvanced advanced, MoveToExit moveToExit)
	{
		m_Running = running;
		m_Advanced = advanced;
		m_MoveToExit = moveToExit;
	}

	public AgingBoundary<TestAgingContext> Boundary => m_Advanced.Boundary;

	public AgingRule<TestAgingContext>[] Rules => new[]
	{
		AgingRule<TestAgingContext>.In(m_Running, new GuardIsClose(), AgingAction<TestAgingContext>.Wait(new GuardHasLeft(), 5f)),
		AgingRule<TestAgingContext>.In(m_Running, AgingAction<TestAgingContext>.Do(m_MoveToExit.Operation)),
	};

	public AgingRule<TestAgingContext>[] Shortcut => new[]
	{
		AgingRule<TestAgingContext>.In(m_Running, AgingAction<TestAgingContext>.Command(new TestSkipStageCommand())),
	};

	public float LimitSeconds => 120f;

	public int LimitOperations => 0;

	public bool Requires(TestAgingContext context) => context.Stage == 0;

	private sealed class GuardIsClose : IAgingCondition<TestAgingContext>
	{
		public bool Holds(TestAgingContext context) => context.GuardDistance < 3f;
	}

	private sealed class GuardHasLeft : IAgingCondition<TestAgingContext>
	{
		public bool Holds(TestAgingContext context) => context.GuardDistance >= 3f;
	}
}

public sealed class ReachSecondStage : IAgingGoal<TestAgingContext>
{
	public IAgingCondition<TestAgingContext>[] Invariants => new IAgingCondition<TestAgingContext>[] { new StageIsValid() };

	public float LimitSeconds => 600f;

	public bool IsAchieved(TestAgingContext context) => context.Stage >= 1;

	public float Progress(TestAgingContext context) => context.Stage;

	private sealed class StageIsValid : IAgingCondition<TestAgingContext>
	{
		public bool Holds(TestAgingContext context) => context.Stage >= 0;
	}
}

public sealed class RetryButton : IAgingElement<TestAgingContext>
{
	public AgingUIAction Action => AgingUIAction.Press;

	public AgingReaction<TestAgingContext> Expects => AgingReaction<TestAgingContext>.SceneChanges();

	public bool TakesEffectTwice => false;

	public bool Matches(TestAgingContext context, AgingUIElement element) => element.Role == AgingUIRole.Button && element.Text == ""Retry"";

	public string Value(TestAgingContext context) => null;
}

public sealed class BuyButton : IAgingElement<TestAgingContext>
{
	public AgingUIAction Action => AgingUIAction.Press;

	public AgingReaction<TestAgingContext> Expects => AgingReaction<TestAgingContext>.Nothing();

	public bool TakesEffectTwice => true;

	public bool Matches(TestAgingContext context, AgingUIElement element) => element.Text == ""Buy"";

	public string Value(TestAgingContext context) => null;
}

public sealed class CloseButton : IAgingElement<TestAgingContext>
{
	public AgingUIAction Action => AgingUIAction.Press;

	public AgingReaction<TestAgingContext> Expects => AgingReaction<TestAgingContext>.SceneChanges();

	public bool TakesEffectTwice => false;

	public bool Matches(TestAgingContext context, AgingUIElement element) => element.Text == ""Close"";

	public string Value(TestAgingContext context) => null;
}

public sealed class Shop
{
	public AgingUIScene<TestAgingContext> Scene { get; } = AgingUIScene<TestAgingContext>.Of<TestShopRoot>();
}

public sealed class LeaveShop
{
	public LeaveShop(Shop shop, BuyButton buy, CloseButton close) =>
		Resolve = new AgingResolveFlow<TestAgingContext>(
			shop.Scene,
			30f,
			AgingRule<TestAgingContext>.In(shop.Scene, AgingAction<TestAgingContext>.Do(buy)),
			AgingRule<TestAgingContext>.In(shop.Scene, AgingAction<TestAgingContext>.Do(close)));

	public AgingResolveFlow<TestAgingContext> Resolve { get; }
}

public sealed class NoBuying
{
	public NoBuying(BuyButton buy) =>
		Restriction = new AgingRestriction<TestAgingContext>(AgingRestrictionKind.Forbidden, AgingAction<TestAgingContext>.Do(buy));

	public AgingRestriction<TestAgingContext> Restriction { get; }
}

public sealed class CloseErrorDialog
{
	public CloseErrorDialog(RetryButton retry) =>
		Resolve = new AgingResolveFlow<TestAgingContext>(
			Dexc.DebugDialogKind.Error,
			30f,
			AgingRule<TestAgingContext>.When(new Always(), AgingAction<TestAgingContext>.Do(retry)));

	public AgingResolveFlow<TestAgingContext> Resolve { get; }

	private sealed class Always : IAgingCondition<TestAgingContext>
	{
		public bool Holds(TestAgingContext context) => true;
	}
}

public sealed class ReachSecondStageStrategy
{
	public ReachSecondStageStrategy(ReachSecondStage goal, ClearFirstStage clearFirstStage) =>
		Strategy = new AgingStrategy<TestAgingContext>(
			goal,
			2,
			AgingRule<TestAgingContext>.When(new Always(), AgingAction<TestAgingContext>.Run(clearFirstStage)));

	public AgingStrategy<TestAgingContext> Strategy { get; }

	private sealed class Always : IAgingCondition<TestAgingContext>
	{
		public bool Holds(TestAgingContext context) => true;
	}
}

public sealed class Standard
{
	public AgingPolicy<TestAgingContext> Policy { get; } = new AgingPolicy<TestAgingContext>(null, null, null);
}

public static class AgingEntry
{
	public static void Declare(AgingSet<TestAgingContext> set)
	{
		var stageIndex = new StageIndex();
		set.Add(stageIndex, ""StageIndex"", ""Common/StageIndex.cs"");
		var exitDirection = new ExitDirection();
		set.Add(exitDirection, ""ExitDirection"", ""Common/ExitDirection.cs"");
		var busy = new Busy();
		set.Add(busy, ""Busy"", ""Common/Busy.cs"");
		var stageAdvanced = new StageAdvanced(stageIndex);
		set.Add(stageAdvanced.Boundary, ""StageAdvanced"", ""Common/StageAdvanced.cs"");
		var moveToExit = new MoveToExit(exitDirection, stageAdvanced);
		set.Add(moveToExit.Operation, ""MoveToExit"", ""Common/MoveToExit.cs"");
		var stageRunning = new StageRunning(moveToExit);
		set.Add(stageRunning, ""StageRunning"", ""Common/StageRunning.cs"");
		var clearFirstStage = new ClearFirstStage(stageRunning, stageAdvanced, moveToExit);
		set.Add(clearFirstStage, ""ClearFirstStage"", ""Common/ClearFirstStage.cs"");
		var reachSecondStage = new ReachSecondStage();
		set.Add(reachSecondStage, ""ReachSecondStage"", ""Common/ReachSecondStage.cs"");
		var retryButton = new RetryButton();
		set.Add(retryButton, ""RetryButton"", ""Common/RetryButton.cs"");
		var buyButton = new BuyButton();
		set.Add(buyButton, ""BuyButton"", ""Common/BuyButton.cs"");
		var closeButton = new CloseButton();
		set.Add(closeButton, ""CloseButton"", ""Common/CloseButton.cs"");
		var shop = new Shop();
		set.Add(shop.Scene, ""Shop"", ""Common/Shop.cs"");
		var leaveShop = new LeaveShop(shop, buyButton, closeButton);
		set.Add(leaveShop.Resolve, ""LeaveShop"", ""Common/LeaveShop.cs"");
		var noBuying = new NoBuying(buyButton);
		set.Add(noBuying.Restriction, ""NoBuying"", ""Common/NoBuying.cs"");
		var closeErrorDialog = new CloseErrorDialog(retryButton);
		set.Add(closeErrorDialog.Resolve, ""CloseErrorDialog"", ""Common/CloseErrorDialog.cs"");
		var strategy = new ReachSecondStageStrategy(reachSecondStage, clearFirstStage);
		set.Add(strategy.Strategy, ""ReachSecondStageStrategy"", ""Common/ReachSecondStageStrategy.cs"");
		var standard = new Standard();
		set.Add(standard.Policy, ""Standard"", ""Common/Standard.cs"");
	}
}
";
	}

	/// <summary>A command of the debug menu a shortcut names.</summary>
	public sealed class TestSkipStageCommand : DebugCommand
	{
		protected override void Execute() { }
	}

	/// <summary>
	/// Compiles definitions the way the control side will: outside the build, against the assemblies of the game. It uses
	/// the compiler the Editor ships with.
	/// </summary>
	internal static class AgingTestCompiler
	{
		private const int TimeoutMilliseconds = 120_000;

		public static byte[] Compile(string name, string source)
		{
			var folder = Path.GetFullPath(Path.Combine("Temp", "DexcAgingTests"));
			Directory.CreateDirectory(folder);
			var sourcePath = Path.Combine(folder, name + ".cs");
			var output = Path.Combine(folder, name + ".dll");
			File.WriteAllText(sourcePath, source);
			var contents = EditorApplication.applicationContentsPath;
			var scripts = Path.GetFullPath(Path.Combine("Library", "ScriptAssemblies"));
			var references = new[]
			{
				Path.Combine(contents, "NetStandard", "ref", "2.1.0", "netstandard.dll"),
				Path.Combine(contents, "Managed", "UnityEngine", "UnityEngine.CoreModule.dll"),
				Path.Combine(scripts, "Dexc.Aging.dll"),
				Path.Combine(scripts, "Dexc.Runtime.dll"),
				Path.Combine(scripts, "Unity.InputSystem.dll"),
				Path.Combine(scripts, "DexcDebugger.Tests.Aging.dll"),
			};
			var arguments = new[] { Path.Combine(contents, "DotNetSdkRoslyn", "csc.dll"), "-nologo", "-noconfig", "-nostdlib+", "-target:library", "-langversion:9.0", "-debug-", "-out:" + output }
				.Concat(references.Select(reference => "-r:" + reference))
				.Append(sourcePath);
			var start = new ProcessStartInfo(Path.Combine(contents, "NetCoreRuntime", "dotnet.exe"))
			{
				Arguments = string.Join(" ", arguments.Select(argument => "\"" + argument + "\"")),
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
			};
			using (var process = Process.Start(start))
			{
				var errors = process.StandardError.ReadToEndAsync();
				var text = process.StandardOutput.ReadToEnd();
				if (!process.WaitForExit(TimeoutMilliseconds))
				{
					process.Kill();
					throw new TimeoutException("The compiler did not finish.");
				}

				if (process.ExitCode != 0)
					throw new InvalidOperationException("The definitions did not compile:\n" + text + errors.Result);
			}

			return File.ReadAllBytes(output);
		}
	}
}
