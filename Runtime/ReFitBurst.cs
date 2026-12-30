using Orbiters.Toolkit.Meshes;

namespace Orbiters.ReFit
{
    /// <summary>
    /// ReFit's [BurstCompile] entries: where Burst cannot compile one, all their loops run managed, with the same bits
    /// (<see cref="BurstEntries"/>).
    /// </summary>
    internal static class ReFitBurst
    {
        internal static readonly BurstEntries Entries = new BurstEntries("ReFit");
    }
}
