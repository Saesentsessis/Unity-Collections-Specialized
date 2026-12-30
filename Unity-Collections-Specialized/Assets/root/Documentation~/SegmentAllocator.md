# Many small arrays in one buffer

When you have thousands of short lists that grow and shrink (the users of an object, adjacency lists),
`UnsafeSegmentAllocator<T>` keeps them all in one native buffer instead of one allocation each. It rents power-of-two
blocks (`Segment`s) and is a buddy allocator: a returned block merges with its free neighbour, so free space coalesces
back into large blocks, and the buffer doubles when no free block is large enough.

1. Create one allocator and keep it in one place (a field you pass by `ref`): it has no safety handle, and copies of
   the struct don't share its bookkeeping after it grows.
2. Keep one `Segment` and one element count per small list. A segment is an offset, not a pointer, so it stays valid
   when the buffer moves.
3. Grow a segment with `Resize` when it is full, write with `ElementAt`, and `Return` it when the list empties.

<!-- cs: body group=segments prelude="int userId = 42; int index = 0;" -->
```csharp
using Saesentsessis.Collections;
using Unity.Collections;

var segments = new UnsafeSegmentAllocator<int>(64, Allocator.Persistent);
var users = Segment.Null;
var count = 0;

// Add: grow when full (in place when the block's neighbour is free).
if (count == users.Length)
    segments.Resize(ref users, count + 1);
segments.ElementAt(users, count++) = userId;

// Remove at index: swap back; return the block with the last element.
segments.ElementAt(users, index) = segments.ElementAt(users, --count);
if (count == 0)
{
    segments.Return(users);
    users = Segment.Null;
}

segments.Dispose();
```

Blocks hold at least 8 bytes (their free-list links), so `MinOrder` is 1 for 4-byte elements: the smallest segment of
`int` holds 2 elements. Pointers and spans from `GetUnsafePtr` / `AsSpan` are valid only until the next `Rent` or
`Resize`.

## Reference

| Member | Description |
|---|---|
| `new UnsafeSegmentAllocator<T>(capacity, allocator)` | Creates the shared buffer (rounded up to a power of two). |
| `Rent(length)` | A segment of at least `length` elements (a power of two); content undefined. |
| `Resize(ref segment, length)` | Grows a segment and keeps its content; in place when possible. Rents when the segment is null. Returns whether the segment changed. |
| `Return(segment)` | Gives a segment back. Returning `Segment.Null` does nothing. |
| `ElementAt(segment, i)` | A reference to element `i` of a segment. |
| `AsSpan(segment)`, `GetUnsafePtr(segment)` | The segment's elements; valid until the next `Rent` or `Resize`. |
| `Capacity`, `RentedLength`, `MinOrder` | Buffer size, elements in rented segments, smallest segment order. |
| `Clear()`, `Dispose()` | Return every segment at once; free the buffer. |
| `Segment.Null`, `Length`, `IsNull` | The empty segment (the default value), a segment's element count, and the null test. |
