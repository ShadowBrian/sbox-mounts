using System;
using System.Text;

namespace BaldursGate3.Formats;

/// <summary>
/// Reader for the Granny 3D container (GR2): header, section table, fixups and the
/// self-describing type tree Larian ships with Baldur's Gate 3's models.
/// Only the 32-bit little-endian variant is handled; every shipped file uses it.
/// </summary>
internal sealed class Gr2File
{
	/// <summary>The two 64-bit little-endian magic values BG3 ships (models and clips).</summary>
	static readonly byte[][] Magic64 =
	[
		[0xe5, 0x2f, 0x4a, 0xe1, 0x6f, 0xc2, 0x8a, 0xee, 0x1e, 0xd2, 0xb4, 0x4c, 0x90, 0xd7, 0x55, 0xaf],
		[0xe5, 0x9b, 0x49, 0x5e, 0x6f, 0x63, 0x1f, 0x14, 0x1e, 0x13, 0xeb, 0xa9, 0x90, 0xbe, 0xed, 0xc4]
	];

	const int BitKnit1 = 3;
	const int HeaderOffset = 32;

	/// <summary>Type members are stored one per 44-byte record.</summary>
	const int MemberStride = 44;

	/// <summary>BG3 Granny files are 64-bit: references are 8 bytes wide.</summary>
	const int PointerSize = 8;

	readonly byte[] _data;
	int[] _sectionBase;

	/// <summary>The type tree's root member list.</summary>
	public int RootType { get; }

	/// <summary>The file's root object.</summary>
	public int RootObject { get; }

	public uint Version { get; }

	Gr2File( byte[] data, int[] sectionBase, uint version, int rootType, int rootObject )
	{
		_data = data;
		_sectionBase = sectionBase;
		Version = version;
		RootType = rootType;
		RootObject = rootObject;
	}

	public static Gr2File Open( byte[] source )
	{
		ArgumentNullException.ThrowIfNull( source );

		if ( source.Length < 32 + 0x48 || !Magic64.Any( magic => source.AsSpan( 0, 16 ).SequenceEqual( magic ) ) )
			throw new InvalidDataException( "Not a 64-bit little-endian GR2 file." );

		var version = ReadUInt( source, HeaderOffset );
		if ( version is < 6 or > 7 )
			throw new NotSupportedException( $"GR2 version {version} is not supported." );

		var sectionsOffset = ReadInt( source, HeaderOffset + 12 );
		var sectionCount = ReadInt( source, HeaderOffset + 16 );
		var rootTypeSection = ReadInt( source, HeaderOffset + 20 );
		var rootTypeOffset = ReadInt( source, HeaderOffset + 24 );
		var rootObjectSection = ReadInt( source, HeaderOffset + 28 );
		var rootObjectOffset = ReadInt( source, HeaderOffset + 32 );

		if ( sectionCount is < 1 or > 64 )
			throw new InvalidDataException( $"GR2 file claims {sectionCount} sections." );

		var sectionTable = HeaderOffset + sectionsOffset;
		var sections = new Section[sectionCount];
		var total = 0;

		for ( var i = 0; i < sectionCount; i++ )
		{
			var at = sectionTable + i * 44;
			sections[i] = new Section(
				ReadInt( source, at ),
				ReadInt( source, at + 4 ),
				ReadInt( source, at + 8 ),
				ReadInt( source, at + 12 ),
				ReadInt( source, at + 28 ),
				ReadInt( source, at + 32 ) );

			total += sections[i].Size;
		}

		var data = new byte[total];
		var sectionBase = new int[sectionCount];
		var cursor = 0;

		for ( var i = 0; i < sectionCount; i++ )
		{
			sectionBase[i] = cursor;

			var section = sections[i];
			if ( section.Size > 0 )
				Array.Copy( Decompress( source, section ), 0, data, cursor, section.Size );

			cursor += section.Size;
		}

		for ( var i = 0; i < sectionCount; i++ )
		{
			var section = sections[i];
			if ( section.Size > 0 )
				ApplyFixups( source, data, sectionBase, i, section );
		}

		var file = new Gr2File( data, sectionBase, version, sectionBase[rootTypeSection] + rootTypeOffset, sectionBase[rootObjectSection] + rootObjectOffset );
		file.ValidateRoot();

		return file;
	}

	static byte[] Decompress( byte[] source, Section section )
	{
		if ( section.Compression == 0 )
		{
			var raw = new byte[section.Size];
			Array.Copy( source, section.DataOffset, raw, 0, section.Size );
			return raw;
		}

		if ( section.Compression is < BitKnit1 or > 4 )
			throw new NotSupportedException( $"GR2 section compression {section.Compression} is not supported." );

		var compressed = new byte[section.StoredSize];
		Array.Copy( source, section.DataOffset, compressed, 0, section.StoredSize );
		return BitKnit2.Decompress( compressed, section.Size );
	}

	/// <summary>Turns each stored (section, offset) pointer into an address in the merged buffer.</summary>
	static void ApplyFixups( byte[] source, byte[] data, int[] sectionBase, int index, Section section )
	{
		if ( section.FixupCount == 0 )
			return;

		var size = section.FixupCount * 12;
		byte[] fixups;

		if ( section.Compression >= BitKnit1 )
		{
			var compressedSize = ReadInt( source, section.FixupOffset );
			var compressed = new byte[compressedSize];
			Array.Copy( source, section.FixupOffset + 4, compressed, 0, compressedSize );
			fixups = BitKnit2.Decompress( compressed, size );
		}
		else
		{
			fixups = new byte[size];
			Array.Copy( source, section.FixupOffset, fixups, 0, size );
		}

		for ( var i = 0; i < fixups.Length; i += 12 )
		{
			var from = sectionBase[index] + ReadInt( fixups, i );
			var to = sectionBase[ReadInt( fixups, i + 4 )] + ReadInt( fixups, i + 8 );
			WritePointer( data, from, to, PointerSize );
		}
	}

	void ValidateRoot()
	{
		if ( RootType < 0 || RootType + MemberStride > _data.Length )
			throw new InvalidDataException( "GR2 root type is outside the file." );

		if ( RootObject < 0 || RootObject + 4 > _data.Length )
			throw new InvalidDataException( "GR2 root object is outside the file." );
	}

	/// <summary>Reads one member of a type definition list.</summary>
	public TypeMember ReadMember( int address )
	{
		if ( address < 0 || address + MemberStride > _data.Length )
			throw new InvalidDataException( "GR2 type member is outside the file." );

		return new TypeMember(
			Kind: ReadInt( _data, address ),
			NameAddress: ReadInt( _data, address + 4 ),
			Children: ReadInt( _data, address + 12 ),
			ArraySize: ReadInt( _data, address + 20 ) );
	}

	/// <summary>Walks a member list up to its terminating <see cref="MemberKind.End"/>.</summary>
	public List<TypeMember> ReadMembers( int address )
	{
		var members = new List<TypeMember>();

		while ( true )
		{
			var member = ReadMember( address );
			if ( member.Kind == MemberKind.End )
				return members;

			members.Add( member );
			address += MemberStride;
		}
	}

	public string ReadName( int address ) => address == 0 ? string.Empty : ReadString( address );

	/// <summary>Bytes one member occupies, including its fixed array width.</summary>
	public int MemberSize( TypeMember member ) => ValueSize( member ) * Math.Max( 1, member.ArraySize );

	int ValueSize( TypeMember member ) => member.Kind switch
	{
		MemberKind.Inline => ListSize( member.Children ),
		MemberKind.Reference or MemberKind.String or MemberKind.EmptyReference => PointerSize,
		MemberKind.ReferenceToArray or MemberKind.ArrayOfReferences => PointerSize + 4,
		MemberKind.VariantReference => PointerSize * 2,
		MemberKind.ReferenceToVariantArray => PointerSize * 2 + 4,
		MemberKind.Transform => 68,
		MemberKind.Int32 or MemberKind.UInt32 or MemberKind.Real32 => 4,
		MemberKind.Int16 or MemberKind.UInt16 or MemberKind.Real16 or MemberKind.BinormalInt16 or MemberKind.NormalUInt16 => 2,
		MemberKind.Int8 or MemberKind.UInt8 or MemberKind.BinormalInt8 or MemberKind.NormalUInt8 => 1,
		_ => throw new NotSupportedException( $"GR2 member kind {member.Kind} has no known size." )
	};

	/// <summary>Bytes a whole member list occupies.</summary>
	public int ListSize( int address )
	{
		var size = 0;
		foreach ( var member in ReadMembers( address ) )
			size += MemberSize( member );

		return size;
	}

	/// <summary>Finds a named member of a type definition list, with its offset in the object.</summary>
	public bool TryFind( int listAddress, string name, out TypeMember member, out int offset )
	{
		offset = 0;

		foreach ( var candidate in ReadMembers( listAddress ) )
		{
			if ( string.Equals( ReadName( candidate.NameAddress ), name, StringComparison.OrdinalIgnoreCase ) )
			{
				member = candidate;
				return true;
			}

			offset += MemberSize( candidate );
		}

		member = default;
		return false;
	}

	/// <summary>A member list read from an object field, pointing at the inner type's members.</summary>
	public int ChildList( TypeMember member ) => member.Children;

	public int ReadInt( int address ) => ReadInt( _data, address );

	/// <summary>Debug access to the merged section buffer.</summary>
	public byte[] Slice( int address, int count ) => _data.AsSpan( address, count ).ToArray();

	public int Length => _data.Length;

	public uint ReadUInt( int address ) => ReadUInt( _data, address );

	public float ReadFloat( int address ) => BitConverter.Int32BitsToSingle( ReadInt( _data, address ) );

	public ushort ReadUShort( int address ) => (ushort)( _data[address] | ( _data[address + 1] << 8 ) );

	public short ReadShort( int address ) => (short)ReadUShort( address );

	public byte ReadByte( int address ) => _data[address];

	public float ReadHalf( int address ) => (float)BitConverter.UInt16BitsToHalf( ReadUShort( address ) );

	/// <summary>Reads one 64-bit reference, which always lands inside the file.</summary>
	public int ReadPointer( int address ) => ReadInt( _data, address );

	public string ReadString( int address )
	{
		var end = Array.IndexOf( _data, (byte)0, address );
		if ( end < 0 )
			end = _data.Length;

		return Encoding.UTF8.GetString( _data, address, end - address );
	}

	/// <summary>Reads a reference-to-array field: a count followed by an absolute address.</summary>
	public (int Address, int Count) ReadArray( int address )
	{
		var count = ReadInt( _data, address );
		var pointer = ReadInt( _data, address + 4 );

		if ( pointer <= 0 || count <= 0 || pointer >= _data.Length )
			return (0, 0);

		return (pointer, count);
	}

	/// <summary>Copies out a run of fixed-size records.</summary>
	public byte[] ReadRecords( int address, int count, int size )
	{
		var buffer = new byte[count * size];
		Array.Copy( _data, address, buffer, 0, buffer.Length );

		return buffer;
	}

	static int ReadInt( byte[] source, int at )
	{
		if ( at < 0 || at + 4 > source.Length )
			throw new InvalidDataException( "GR2 read past the end of the file." );

		return source[at] | ( source[at + 1] << 8 ) | ( source[at + 2] << 16 ) | ( source[at + 3] << 24 );
	}

	static uint ReadUInt( byte[] source, int at ) => (uint)ReadInt( source, at );

	static void WritePointer( byte[] target, int at, int value, int pointerSize )
	{
		target[at] = (byte)value;
		target[at + 1] = (byte)( value >> 8 );
		target[at + 2] = (byte)( value >> 16 );
		target[at + 3] = (byte)( value >> 24 );

		if ( pointerSize == 8 && at + 8 <= target.Length )
		{
			target[at + 4] = 0;
			target[at + 5] = 0;
			target[at + 6] = 0;
			target[at + 7] = 0;
		}
	}

	readonly record struct Section( int Compression, int DataOffset, int StoredSize, int Size, int FixupOffset, int FixupCount );

	public readonly record struct TypeMember( int Kind, int NameAddress, int ArraySize, int Children );

	public static class MemberKind
	{
		public const int End = 0;
		public const int Inline = 1;
		public const int Reference = 2;
		public const int ReferenceToArray = 3;
		public const int ArrayOfReferences = 4;
		public const int VariantReference = 5;
		public const int ReferenceToVariantArray = 7;
		public const int String = 8;
		public const int Transform = 9;
		public const int Real32 = 10;
		public const int Int8 = 11;
		public const int UInt8 = 12;
		public const int BinormalInt8 = 13;
		public const int NormalUInt8 = 14;
		public const int Int16 = 15;
		public const int UInt16 = 16;
		public const int BinormalInt16 = 17;
		public const int NormalUInt16 = 18;
		public const int Int32 = 19;
		public const int UInt32 = 20;
		public const int Real16 = 21;
		public const int EmptyReference = 22;
	}
}
