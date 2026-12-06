namespace BaldursGate3.Pak;

/// <summary>How the bytes of a packaged file are stored.</summary>
internal enum PakCompression : byte
{
	None = 0,
	Zlib = 1,
	Lz4 = 2,
	Zstd = 3
}

/// <summary>A single file recorded in a package's file table.</summary>
internal readonly record struct PakEntry( string Path, int Part, byte Flags, long Offset, uint SizeOnDisk, uint Size )
{
	public PakCompression Compression => (PakCompression)( Flags & 0x0f );
}
