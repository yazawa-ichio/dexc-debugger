using System.Diagnostics;

namespace Dexc.Navigation
{
	/// <summary>
	/// How long one piece of work may run per call, and after how long in total it stops yielding and runs to the end.
	/// One budget is for one piece of work: a collection, or a search.
	/// </summary>
	public sealed class WorkBudget
	{
		readonly double m_SliceMilliseconds;
		readonly double m_ForceAfterMilliseconds;
		readonly Stopwatch m_Total = new Stopwatch();
		readonly Stopwatch m_Slice = new Stopwatch();

		/// <param name="sliceMilliseconds">The time one call may take.</param>
		/// <param name="forceAfterMilliseconds">The time since the first call after which the work runs to the end in one call.</param>
		public WorkBudget(double sliceMilliseconds, double forceAfterMilliseconds = double.PositiveInfinity)
		{
			m_SliceMilliseconds = sliceMilliseconds;
			m_ForceAfterMilliseconds = forceAfterMilliseconds;
		}

		/// <summary>How many calls the work took so far.</summary>
		public int Slices { get; private set; }

		public double LongestSliceMilliseconds { get; private set; }

		/// <summary>The time spent working, without the time between calls.</summary>
		public double WorkedMilliseconds { get; private set; }

		/// <summary>Whether the total time ran out, so the work no longer yields.</summary>
		public bool IsForced => m_Total.Elapsed.TotalMilliseconds >= m_ForceAfterMilliseconds;

		/// <summary>Whether the current call used up its time. Never true once the work is forced.</summary>
		public bool IsSliceOver => m_Slice.Elapsed.TotalMilliseconds >= m_SliceMilliseconds && !IsForced;

		/// <summary>Whether a call may take as long as the work needs: no time was set for a call, or the work is forced.</summary>
		public bool IsUnlimited => double.IsPositiveInfinity(m_SliceMilliseconds) || IsForced;

		internal void BeginSlice()
		{
			if (!m_Total.IsRunning)
			{
				m_Total.Start();
			}

			Slices++;
			m_Slice.Restart();
		}

		internal void EndSlice()
		{
			m_Slice.Stop();
			var elapsed = m_Slice.Elapsed.TotalMilliseconds;
			WorkedMilliseconds += elapsed;
			if (elapsed > LongestSliceMilliseconds)
			{
				LongestSliceMilliseconds = elapsed;
			}
		}
	}
}
