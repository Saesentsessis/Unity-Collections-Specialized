namespace Saesentsessis.Collections.Benchmarks.Values
{
	/// <summary>A 4-byte element: an <c>int</c>.</summary>
	public readonly struct Value4 : IBenchmarkValue<Value4>
	{
		private readonly int _value; // 4 B

		private Value4(int value) => _value = value;

		public int Value => _value;

		public Value4 Create(int value) => new(value);
	}
}
