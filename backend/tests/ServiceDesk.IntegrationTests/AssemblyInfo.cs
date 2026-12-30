using Xunit;

// SQL integration classes each own a database and run real migrations; running them sequentially
// keeps LocalDB and hosted SQL Server test runs deterministic without slowing the suite noticeably.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
