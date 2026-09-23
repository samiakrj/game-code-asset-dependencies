// Assembly-level MSTest configuration.
// Method-level parallelism keeps the suite fast and is safe because every
// test builds its own graph and shares no mutable state.
[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]
