using System.Runtime.InteropServices;

namespace Saesentsessis.Collections
{
    [StructLayout(LayoutKind.Sequential, Pack = 4, Size = 8)]
    public struct StableIndexMetadata
    {
        public int ReverseId;   // Reverse ID: Which ID owns the data at this dense index?
        public int Version;     // Generation count to detect stale handles
    }
}