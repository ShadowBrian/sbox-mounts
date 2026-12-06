using System;
using System.Text;

namespace BaldursGate3.Formats;

/// <summary>
/// Reader for Larian's LSF resource format (LSOF): a flat node table where each node owns
/// typed attributes, used by the game for materials, visuals and merged asset data.
/// </summary>
internal sealed class LsfFile
{
	public const uint Magic = 0x464f534c; // "LSOF"

	const int ShortNodeSize = 12;
	const int ShortAttributeSize = 12;
	const int LongNodeSize = 16;
	const int LongAttributeSize = 16;

	readonly byte[] _strings;
	readonly byte[] _nodes;
	readonly byte[] _attributes;
	readonly byte[] _values;
	readonly string[][] _nameChains;
	readonly int[] _valueOffsets;
	readonly int _nodeSize;
	readonly int _attributeSize;

	public int NodeCount => _nodes.Length / _nodeSize;

	LsfFile( byte[] strings, byte[] nodes, byte[] attributes, byte[] values, int nodeSize, int attributeSize )
	{
		_strings = strings;
		_nodes = nodes;
		_attributes = attributes;
		_values = values;
		_nodeSize = nodeSize;
		_attributeSize = attributeSize;
		_nameChains = ReadStringChains( strings );
		_valueOffsets = ReadValueOffsets( attributes, attributeSize );
	}

	/// <summary>Values are packed back to back in attribute order; resolve every offset once.</summary>
	static int[] ReadValueOffsets( byte[] attributes, int attributeSize )
	{
		var count = attributes.Length / attributeSize;
		var offsets = new int[count];

		if ( attributeSize == LongAttributeSize )
		{
			for ( var i = 0; i < count; i++ )
				offsets[i] = ReadInt( attributes, i * attributeSize + 12 );

			return offsets;
		}

		var running = 0;
		for ( var i = 0; i < count; i++ )
		{
			offsets[i] = running;
			running += (int)( ReadUInt( attributes, i * attributeSize + 4 ) >> 6 );
		}

		return offsets;
	}

	public static LsfFile Open( byte[] source )
	{
		ArgumentNullException.ThrowIfNull( source );

		if ( source.Length < 64 || ReadUInt( source, 0 ) != Magic )
			throw new InvalidDataException( "Not an LSF resource." );

		var version = ReadUInt( source, 4 );
		var stringsSize = (int)ReadUInt( source, 16 );
		var stringsDisk = (int)ReadUInt( source, 20 );
		var keysSize = (int)ReadUInt( source, 24 );
		var keysDisk = (int)ReadUInt( source, 28 );
		var nodesSize = (int)ReadUInt( source, 32 );
		var nodesDisk = (int)ReadUInt( source, 36 );
		var attributesSize = (int)ReadUInt( source, 40 );
		var attributesDisk = (int)ReadUInt( source, 44 );
		var valuesSize = (int)ReadUInt( source, 48 );
		var valuesDisk = (int)ReadUInt( source, 52 );
		var compression = source[56];
		var metadataFormat = ReadUInt( source, 60 );

		var extended = version >= 7 && metadataFormat == 1;
		var cursor = 64;

		var strings = ReadSection( source, ref cursor, stringsSize, stringsDisk, compression );
		ReadSection( source, ref cursor, keysSize, keysDisk, compression ); // adjacency keys, unused
		var nodes = ReadSection( source, ref cursor, nodesSize, nodesDisk, compression );
		var attributes = ReadSection( source, ref cursor, attributesSize, attributesDisk, compression );
		var values = ReadSection( source, ref cursor, valuesSize, valuesDisk, compression );

		return new LsfFile( strings, nodes, attributes, values, extended ? LongNodeSize : ShortNodeSize, extended ? LongAttributeSize : ShortAttributeSize );
	}

	static byte[] ReadSection( byte[] source, ref int cursor, int size, int diskSize, byte compression )
	{
		var stored = diskSize == 0 ? size : diskSize;
		var section = source.AsSpan( cursor, stored );
		cursor += stored;

		if ( diskSize == 0 || ( compression & 0x0f ) == 0 )
			return section.ToArray();

		if ( ( compression & 0x0f ) == 2 )
		{
			var output = new byte[size];
			var written = Pak.Lz4Block.Decompress( section, output );
			if ( written != size )
				throw new InvalidDataException( $"LSF LZ4 section decompressed to {written} of {size} bytes." );
			return output;
		}

		throw new NotSupportedException( $"Compressed LSF sections (flags 0x{compression:x2}) are not supported yet." );
	}

	static string[][] ReadStringChains( byte[] strings )
	{
		var offset = 0;
		var chains = (int)ReadUInt( strings, ref offset );
		var result = new string[chains][];

		for ( var i = 0; i < chains; i++ )
		{
			var count = ReadUShort( strings, ref offset );
			var entries = new string[count];

			for ( var k = 0; k < count; k++ )
			{
				var length = ReadUShort( strings, ref offset );
				entries[k] = Encoding.UTF8.GetString( strings, offset, length );
				offset += length;
			}

			result[i] = entries;
		}

		return result;
	}

	public string NodeName( int node )
	{
		var at = node * _nodeSize;
		return Resolve( ReadUInt( _nodes, at ) );
	}

	public int NodeParent( int node )
	{
		var at = node * _nodeSize;
		return _nodeSize == ShortNodeSize ? ReadInt( _nodes, at + 8 ) : ReadInt( _nodes, at + 4 );
	}

	public int NodeAttribute( int node )
	{
		var at = node * _nodeSize;
		return _nodeSize == ShortNodeSize ? ReadInt( _nodes, at + 4 ) : ReadInt( _nodes, at + 12 );
	}

	public int AttributeCount => _attributes.Length / _attributeSize;

	public string AttributeName( int attribute ) => Resolve( ReadUInt( _attributes, attribute * _attributeSize ) );

	public int AttributeType( int attribute ) => (int)( ReadUInt( _attributes, attribute * _attributeSize + 4 ) & 0x3f );

	public int AttributeLength( int attribute ) => (int)( ReadUInt( _attributes, attribute * _attributeSize + 4 ) >> 6 );

	public int AttributeNode( int attribute ) => ReadInt( _attributes, attribute * _attributeSize + 8 );

	/// <summary>The raw bytes of an attribute's value in the values section.</summary>
	public ReadOnlySpan<byte> AttributeValue( int attribute )
	{
		var offset = _valueOffsets[attribute];
		var length = AttributeLength( attribute );

		return offset + length <= _values.Length ? _values.AsSpan( offset, length ) : default;
	}

	/// <summary>Reads a string-typed attribute value, or null if the attribute is not a string.</summary>
	public string ReadString( int attribute )
	{
		var type = AttributeType( attribute );
		if ( type is not ( 20 or 21 or 22 or 23 or 29 or 30 or 31 ) )
			return null;

		var bytes = AttributeValue( attribute );
		var end = bytes.IndexOf( (byte)0 );
		if ( end < 0 )
			end = bytes.Length;

		return end == 0 ? string.Empty : Encoding.UTF8.GetString( bytes[..end] );
	}

	/// <summary>Reads a boolean attribute value (type 19).</summary>
	public bool? ReadBool( int attribute )
	{
		if ( AttributeType( attribute ) != 19 )
			return null;

		var bytes = AttributeValue( attribute );
		return bytes.Length >= 1 ? bytes[0] != 0 : null;
	}

	/// <summary>Reads a float attribute value (type 6).</summary>
	public float? ReadFloat( int attribute )
	{
		if ( AttributeType( attribute ) != 6 )
			return null;

		var bytes = AttributeValue( attribute );
		return bytes.Length >= 4 ? BitConverter.ToSingle( bytes ) : null;
	}

	/// <summary>Reads a Vector3 attribute value (type 12).</summary>
	public Vector3? ReadVector3( int attribute )
	{
		if ( AttributeType( attribute ) != 12 )
			return null;

		var bytes = AttributeValue( attribute );
		if ( bytes.Length < 12 )
			return null;

		return new Vector3(
			BitConverter.ToSingle( bytes ),
			BitConverter.ToSingle( bytes[4..] ),
			BitConverter.ToSingle( bytes[8..] ) );
	}

	/// <summary>Every string-valued attribute, paired with the attribute's name.</summary>
	public IEnumerable<(string Name, string Value, int Node)> StringAttributes()
	{
		for ( var i = 0; i < AttributeCount; i++ )
		{
			var type = AttributeType( i );
			if ( type is not ( 20 or 21 or 22 or 23 ) )
				continue;

			var bytes = AttributeValue( i );
			var end = bytes.IndexOf( (byte)0 );
			if ( end < 0 )
				end = bytes.Length;

			if ( end == 0 )
				continue;

			yield return ( AttributeName( i ), Encoding.UTF8.GetString( bytes[..end] ), AttributeNode( i ) );
		}
	}

	/// <summary>Follows a node's parent chain to the root, returning node names from the node up.</summary>
	public List<string> NodePath( int node )
	{
		var path = new List<string>();
		var guard = 0;

		while ( node >= 0 && guard++ < 64 )
		{
			path.Add( NodeName( node ) );
			node = NodeParent( node );
		}

		return path;
	}

	string Resolve( uint handle )
	{
		var chain = (int)( handle >> 16 );
		var index = (int)( handle & 0xffff );

		if ( chain < 0 || chain >= _nameChains.Length )
			return string.Empty;

		var entries = _nameChains[chain];
		return index < entries.Length ? entries[index] : string.Empty;
	}

	static uint ReadUInt( byte[] source, int at ) => (uint)( source[at] | ( source[at + 1] << 8 ) | ( source[at + 2] << 16 ) | ( source[at + 3] << 24 ) );

	static int ReadInt( byte[] source, int at ) => (int)ReadUInt( source, at );

	static uint ReadUInt( byte[] source, ref int at )
	{
		var value = ReadUInt( source, at );
		at += 4;
		return value;
	}

	static ushort ReadUShort( byte[] source, ref int at )
	{
		var value = (ushort)( source[at] | ( source[at + 1] << 8 ) );
		at += 2;
		return value;
	}
}
