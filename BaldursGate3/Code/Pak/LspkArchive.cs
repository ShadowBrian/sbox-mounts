using System;
using System.Text;

namespace BaldursGate3.Pak;

/// <summary>
/// Reader for Larian's LSPK package format, as used by Baldur's Gate 3 (version 18).
/// The file table is decompressed up front; file bodies are read on demand.
/// </summary>
internal sealed class LspkArchive : IDisposable
{
	const uint Signature = 0x4b50534c; // "LSPK"
	const int NameLength = 256;
	const int MaxFiles = 4_000_000;
	const byte SolidFlag = 0x04;

	readonly Stream[] _parts;
	readonly Dictionary<string, PakEntry> _files = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The package's file name inside the game's content folder.</summary>
	public string FileName { get; }

	/// <summary>The LSPK version the package was written with.</summary>
	public uint Version { get; }

	/// <summary>Load order priority; higher priority packages override lower ones.</summary>
	public byte Priority { get; }

	/// <summary>Whether all file bodies are packed into one LZ4 stream instead of per file.</summary>
	public bool Solid { get; }

	public int PartCount => _parts.Length;
	public int Count => _files.Count;
	public IReadOnlyDictionary<string, PakEntry> Files => _files;

	LspkArchive( string fileName, uint version, byte priority, bool solid, Stream[] parts, Dictionary<string, PakEntry> files )
	{
		FileName = fileName;
		Version = version;
		Priority = priority;
		Solid = solid;
		_parts = parts;
		_files = files;
	}

	/// <summary>
	/// Opens a package. <paramref name="openPart"/> supplies the optional <c>_1</c>, <c>_2</c>... part
	/// files of a split package and is only called when the header says there is more than one.
	/// </summary>
	public static LspkArchive Open( Stream main, string fileName, Func<int, Stream> openPart = null! )
	{
		ArgumentNullException.ThrowIfNull( main );

		using var reader = new BinaryReader( main, Encoding.UTF8, true );

		if ( reader.ReadUInt32() != Signature )
			throw new InvalidDataException( $"'{fileName}' is not an LSPK package." );

		var version = reader.ReadUInt32();
		ulong fileListOffset;
		uint fileListSize;
		byte flags, priority;
		ushort partCount;

		switch ( version )
		{
			case 13:
				fileListOffset = reader.ReadUInt32();
				fileListSize = reader.ReadUInt32();
				partCount = reader.ReadUInt16();
				flags = reader.ReadByte();
				priority = reader.ReadByte();
				reader.ReadExactly( new byte[16] ); // package hash
				break;
			case 15:
				fileListOffset = reader.ReadUInt64();
				fileListSize = reader.ReadUInt32();
				flags = reader.ReadByte();
				priority = reader.ReadByte();
				reader.ReadExactly( new byte[16] );
				partCount = 1;
				break;
			case 16:
			case 18:
				fileListOffset = reader.ReadUInt64();
				fileListSize = reader.ReadUInt32();
				flags = reader.ReadByte();
				priority = reader.ReadByte();
				reader.ReadExactly( new byte[16] );
				partCount = reader.ReadUInt16();
				break;
			default:
				throw new NotSupportedException( $"'{fileName}' uses unsupported LSPK version {version}." );
		}

		var solid = ( flags & SolidFlag ) != 0;
		var parts = new Stream[Math.Max( (int)partCount, 1 )];
		parts[0] = main;

		for ( var i = 1; i < parts.Length; i++ )
		{
			if ( openPart is null )
				throw new NotSupportedException( $"'{fileName}' is split across {partCount} parts, but no part opener was given." );

			parts[i] = openPart( i ) ?? throw new FileNotFoundException( $"Package part {i} of '{fileName}' is missing." );
		}

		var files = ReadFileTable( main, fileName, version, fileListOffset, fileListSize );
		return new LspkArchive( fileName, version, priority, solid, parts, files );
	}

	static Dictionary<string, PakEntry> ReadFileTable( Stream main, string fileName, uint version, ulong fileListOffset, uint fileListSize )
	{
		if ( fileListSize == 0 )
			throw new InvalidDataException( $"'{fileName}' has no file table." );

		main.Position = (long)fileListOffset;

		using var reader = new BinaryReader( main, Encoding.UTF8, true );
		var fileCount = reader.ReadInt32();
		var compressedSize = reader.ReadInt32();

		if ( fileCount < 0 || fileCount > MaxFiles )
			throw new InvalidDataException( $"'{fileName}' claims {fileCount} files." );

		if ( compressedSize <= 0 || compressedSize > fileListSize )
			throw new InvalidDataException( $"'{fileName}' has a corrupt file table size ({compressedSize} of {fileListSize})." );

		var entrySize = version >= 18 ? 272 : 296;
		var tableLength = (long)fileCount * entrySize;
		if ( tableLength > int.MaxValue )
			throw new InvalidDataException( $"'{fileName}' file table is too large." );

		var compressed = new byte[compressedSize];
		reader.ReadExactly( compressed );

		var table = new byte[tableLength];
		var written = Lz4Block.Decompress( compressed, table );
		if ( written != table.Length )
			throw new InvalidDataException( $"'{fileName}' file table decompressed to {written} of {table.Length} bytes." );

		var files = new Dictionary<string, PakEntry>( fileCount, StringComparer.OrdinalIgnoreCase );
		using var entries = new MemoryStream( table, writable: false );
		using var entryReader = new BinaryReader( entries, Encoding.UTF8, false );
		var name = new byte[NameLength];

		for ( var i = 0; i < fileCount; i++ )
		{
			if ( entryReader.Read( name, 0, NameLength ) != NameLength )
				throw new InvalidDataException( $"'{fileName}' file table ends mid entry." );

			var path = ReadName( name );
			long offset;
			int part;
			byte flags;
			uint sizeOnDisk, size;

			if ( version >= 18 )
			{
				offset = entryReader.ReadUInt32() | ( (long)entryReader.ReadUInt16() << 32 );
				part = entryReader.ReadByte();
				flags = entryReader.ReadByte();
				sizeOnDisk = entryReader.ReadUInt32();
				size = entryReader.ReadUInt32();
			}
			else
			{
				offset = (long)entryReader.ReadUInt64();
				sizeOnDisk = (uint)entryReader.ReadUInt64();
				size = (uint)entryReader.ReadUInt64();
				part = (int)entryReader.ReadUInt32();
				flags = (byte)entryReader.ReadUInt32();
				entryReader.ReadUInt32(); // crc
				entryReader.ReadUInt32();
			}

			if ( path.Length == 0 )
				continue;

			files[path] = new PakEntry( path, part, flags, offset, sizeOnDisk, size );
		}

		return files;
	}

	static string ReadName( byte[] buffer )
	{
		var length = Array.IndexOf( buffer, (byte)0 );
		if ( length < 0 )
			length = buffer.Length;

		return Encoding.UTF8.GetString( buffer, 0, length );
	}

	/// <summary>Reads and decompresses one packaged file.</summary>
	public byte[] Read( PakEntry entry )
	{
		if ( Solid )
			throw new NotSupportedException( $"'{FileName}' is a solid package; '{entry.Path}' cannot be read on its own." );

		if ( entry.Part < 0 || entry.Part >= _parts.Length )
			throw new InvalidDataException( $"'{entry.Path}' lives in missing part {entry.Part} of '{FileName}'." );

		var compressed = ReadRange( entry.Part, entry.Offset, entry.SizeOnDisk );

		if ( entry.Compression == PakCompression.None )
			return compressed;

		if ( entry.Size == 0 )
			return [];

		var data = new byte[entry.Size];

		switch ( entry.Compression )
		{
			case PakCompression.Lz4:
				var written = Lz4Block.Decompress( compressed, data );
				if ( written != data.Length )
					throw new InvalidDataException( $"'{entry.Path}' decompressed to {written} of {data.Length} bytes." );
				break;

			default:
				throw new NotSupportedException( $"'{entry.Path}' uses {entry.Compression} compression." );
		}

		return data;
	}

	byte[] ReadRange( int part, long offset, uint length )
	{
		if ( length > int.MaxValue )
			throw new InvalidDataException( $"An entry of {length} bytes is too large to read at once." );

		var stream = _parts[part];
		stream.Position = offset;

		var data = new byte[length];
		var total = 0;
		while ( total < data.Length )
		{
			var read = stream.Read( data, total, data.Length - total );
			if ( read <= 0 )
				throw new InvalidDataException( $"'{FileName}' ended inside an entry." );

			total += read;
		}

		return data;
	}

	public void Dispose()
	{
		foreach ( var part in _parts )
			part?.Dispose();
	}
}
