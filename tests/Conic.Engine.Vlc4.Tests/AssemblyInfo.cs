using Xunit;

// One VLC core at a time: several decoding at once starve each other.
[assembly: CollectionBehavior(DisableTestParallelization = true)]