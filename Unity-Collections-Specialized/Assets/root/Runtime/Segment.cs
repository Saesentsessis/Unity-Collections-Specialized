using System;
using System.Runtime.CompilerServices;

namespace Unity.Collections.Specialized
{
	/// <summary>
	/// A block of elements rented from an <see cref="UnsafeSegmentAllocator{T}"/>: where it starts in the allocator's
	/// buffer and its order (it holds 2^<see cref="Order"/> elements). <c>default</c> is <see cref="Null"/>.
	/// </summary>
	/// <remarks>
	/// A segment is addressed by its offset, not a pointer: it stays valid when the allocator's buffer grows (and moves),
	/// until it is returned. The offset is stored plus one, so the default value is the null segment.
	/// </remarks>
	public readonly struct Segment : IEquatable<Segment>
	{
		/// <summary>
		/// No segment (the default value).
		/// </summary>
		public static readonly Segment Null = default;

		private readonly int m_offsetPlusOne;
		private readonly int m_order;

		public Segment(int offset, int order)
		{
			m_offsetPlusOne = offset + 1;
			m_order = order;
		}

		/// <summary>
		/// First element's index in the allocator's buffer; -1 for <see cref="Null"/>.
		/// </summary>
		public int Offset
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => m_offsetPlusOne - 1;
		}

		/// <summary>
		/// The segment holds 2^Order elements.
		/// </summary>
		public int Order
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => m_order;
		}

		/// <summary>
		/// Number of elements the segment holds (0 for <see cref="Null"/>).
		/// </summary>
		public int Length
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => IsNull ? 0 : 1 << m_order;
		}

		public bool IsNull
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => m_offsetPlusOne == 0;
		}

		public bool Equals(Segment other) => m_offsetPlusOne == other.m_offsetPlusOne && m_order == other.m_order;

		public override bool Equals(object obj) => obj is Segment other && Equals(other);

		public override int GetHashCode() => (m_offsetPlusOne * 397) ^ m_order;

		public static bool operator ==(Segment left, Segment right) => left.Equals(right);

		public static bool operator !=(Segment left, Segment right) => !left.Equals(right);

		public override string ToString() => IsNull ? "Segment(Null)" : $"Segment(Offset={Offset}, Length={Length})";
	}
}
