// Scenarios measure concurrency and timing on a shared machine; running them one at a time keeps the counters honest.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
