using System.Runtime.InteropServices;

namespace Saesentsessis.Collections.Benchmarks.Values
{
	/// <summary>
	/// A 64-byte element (one cache line): an <c>int</c> padded to 64 bytes, so every copy moves a whole line, like a
	/// typical gameplay record.
	/// </summary>
	[StructLayout(LayoutKind.Sequential, Size = Size)]
	public readonly struct Value64 : IBenchmarkValue<Value64>
	{
		public const int Size = 64;

		private readonly int _value; // 4 B, then 60 B of padding

		private Value64(int value) => _value = value;

		public int Value => _value;

		public Value64 Create(int value) => new(value);
	}
}
