using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Saesentsessis.Collections.Benchmarks.Runner
{
	/// <summary>Identity comparison, so objects whose types override equality are still told apart.</summary>
	internal sealed class ReferenceComparer : IEqualityComparer<object>
	{
		public static readonly ReferenceComparer Instance = new();

		public new bool Equals(object x, object y) => ReferenceEquals(x, y);

		public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
	}
}
