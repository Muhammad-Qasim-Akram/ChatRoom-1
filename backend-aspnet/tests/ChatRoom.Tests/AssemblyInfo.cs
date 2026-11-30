// Integration tests share process-wide env vars (set by CustomWebApplicationFactory),
// so disable xUnit's cross-class parallelization to avoid races.
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]