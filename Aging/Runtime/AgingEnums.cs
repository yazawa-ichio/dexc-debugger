namespace Dexc.Aging
{
	/// <summary>How the moment to pick an operation is decided in a scene.</summary>
	public enum AgingSceneKind
	{
		/// <summary>When the scene is ready for input: a menu, a command, a dialog.</summary>
		InputWait,

		/// <summary>At an interval and when the situation changes: an action battle, moving in a field.</summary>
		RealTime,

		/// <summary>Never. The scene is waited out: a cutscene, loading.</summary>
		NoInput,
	}

	public enum AgingUIAction
	{
		Press,
		Enter,
		Select,
	}

	public enum AgingUIRole
	{
		Other,
		Button,
		Toggle,
		TextField,
		Slider,
		Dropdown,
		Item,
	}

	public enum AgingDirection
	{
		Increase,
		Decrease,
		Change,
	}

	public enum AgingParameterType
	{
		Flag,
		Number,
		Choice,

		/// <summary>The share of runs of an operation that are meant to succeed.</summary>
		SuccessRate,
	}

	public enum AgingMissionKind
	{
		Playthrough,
		Exploration,
		Load,
		Verification,
	}

	/// <summary>What a mission needs of a goal and policy pair.</summary>
	public enum AgingRequirement
	{
		Achieve,
		Run,
	}

	public enum AgingRestrictionKind
	{
		Forbidden,
		NeedsApproval,
	}

	/// <summary>How much a judgment matters, which decides who is asked.</summary>
	public enum AgingImportance
	{
		Low,
		Middle,
		High,
	}
}
