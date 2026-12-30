# Benchmarks sample

The package's **Benchmarks** sample measures the lists and the segment allocator against Unity's containers and the
usual alternatives (hash maps, free lists, one list per small array) from 1,000 to 1,000,000 elements, in Burst jobs
and in plain C#. It also reports memory per element and the number of allocations each container holds.

1. In Package Manager, select the package, open **Samples** and click **Import** next to Benchmarks.
2. Run it from **Tools > Saesentsessis > Collections Benchmarks**: in the Editor, or as a release IL2CPP player built
   from the same menu (its numbers are the ones to trust: in the Editor, plain C# runs on Mono with collection checks
   always on).
3. The Editor writes its CSV report to `Logs/CollectionsBenchmarks/`; the player writes to its persistent data path,
   or to the path given by `-benchmarkOutput`.

The lists are compared with `NativeHashMap`, `UnsafeHashMap` and `Dictionary` with increasing keys, with a list that
has a free list and generations, and with a swap-back list without stable handles. `UnsafeSegmentAllocator<T>` is
compared with one `UnsafeList` per list, `NativeParallelMultiHashMap` and a flat array. The elements are 4 and 64
bytes large.
