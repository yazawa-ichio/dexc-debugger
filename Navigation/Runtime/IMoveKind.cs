namespace Dexc.Navigation
{
	/// <summary>
	/// A way of moving other than walking, such as a jump or a climb. The application supplies it, because what a
	/// character can do differs from game to game. A <see cref="NearMover"/> asks it about a direction it cannot walk.
	/// </summary>
	public interface IMoveKind
	{
		/// <summary>The name the decision carries, so the application knows which move to make.</summary>
		string Name { get; }

		/// <summary>Whether this move gets the character on in the direction the facts describe, and how much worse than walking it is.</summary>
		bool Offer(in LocalFacts facts, MoveAbility ability, out float penalty);
	}
}
