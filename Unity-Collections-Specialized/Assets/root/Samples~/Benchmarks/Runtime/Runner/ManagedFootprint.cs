using System;
using System.Collections.Generic;
using System.Reflection;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Collections.Benchmarks.Runner
{
	/// <summary>
	/// The managed arrays reachable from an object through its instance fields: what a managed store keeps on the heap.
	/// Exact where the garbage collector's own counters (<c>GC.GetTotalMemory</c>) are too coarse to see one store.
	/// </summary>
	/// <remarks>
	/// Counts array payloads (length × element size; references count as a pointer each and aren't followed), not object
	/// headers or the small objects that hold the arrays. Not thread-safe; reflection, so outside timed code only.
	/// </remarks>
	public static class ManagedFootprint
	{
		private const int MaxDepth = 6;
		private const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic |
			BindingFlags.DeclaredOnly;

		/// <summary>Bytes and number of the managed arrays reachable from <paramref name="root"/>.</summary>
		public static (long Bytes, int Arrays) Of(object root)
		{
			var visited = new HashSet<object>(ReferenceComparer.Instance);
			var arrays = 0;
			var bytes = Walk(root, visited, 0, ref arrays);
			return (bytes, arrays);
		}

		private static long Walk(object value, HashSet<object> visited, int depth, ref int arrays)
		{
			if (value == null || value is string || value is Type || depth > MaxDepth || visited.Add(value) == false)
				return 0;

			if (value is Array array)
			{
				arrays++;
				var elementType = array.GetType().GetElementType();
				var elementBytes = elementType != null && elementType.IsValueType
					? UnsafeUtility.SizeOf(elementType)
					: IntPtr.Size;
				return array.LongLength * elementBytes;
			}

			long bytes = 0;
			for (var type = value.GetType(); type != null && type != typeof(object); type = type.BaseType)
			{
				foreach (var field in type.GetFields(InstanceFields))
				{
					// Only managed references: a pointer field isn't one, and IL2CPP's GetValue hands its raw address back
					// as if it were an object, which crashes the type checks above (Mono boxes it safely).
					if (field.FieldType.IsValueType == false && field.FieldType.IsPointer == false)
						bytes += Walk(field.GetValue(value), visited, depth + 1, ref arrays);
				}
			}

			return bytes;
		}
	}
}
