using System;
using System.Text;

namespace BaldursGate3.Formats;

/// <summary>
/// Reader for Graphine Granite tile sets (<c>.gts</c>) and tile pages (<c>.gtp</c>), the container
/// Baldur's Gate 3 uses for virtual textures. A tile set holds three layers (Albedo, Normal,
/// Physical), a mip chain of tile grids, and the page files that carry the tile payloads.
/// </summary>
internal sealed class GraniteTileSet
{
	public const uint TileSetMagic = 0x47505247; // "GRPG"
	public const uint PageMagic = 0x50415247; // "GRAP"
	public const int MaxLevels = 16;
	public const int MaxLayers = 4;

	readonly byte[] _data;

#pragma warning disable CS8618 // Populated by Open before the set is handed out.

	public uint Version { get; private set; }
	public Guid Id { get; private set; }
	public int LayerCount { get; private set; }
	public int LevelCount { get; private set; }
	public int TileWidth { get; private set; }
	public int TileHeight { get; private set; }
	public int TileBorder { get; private set; }
	public uint PageSize { get; private set; }

	public Layer[] Layers { get; private set; }
	public Level[] Levels { get; private set; }
	public PageFile[] PageFiles { get; private set; }
	public IReadOnlyDictionary<uint, ParameterBlock> Parameters { get; private set; }

	public int FlatTileCount => _flatTileCount;

	int _flatTileOffset;
	int _flatTileCount;
	int _packedTileOffset;
	int _packedTileCount;

	GraniteTileSet( byte[] data )
	{
		_data = data;
	}

	public readonly record struct Layer( uint DataType, uint DefaultColor );

	public readonly record struct Level( uint TilesX, uint TilesY, long TileIndicesOffset );

	public readonly record struct PageFile( string Name, uint NumPages );

	public readonly record struct ParameterBlock( uint Id, uint Codec, uint Size, long InfoOffset );

	/// <summary>One entry of the page/chunk indirection a level's tile grid points into.</summary>
	public readonly record struct FlatTile( ushort PageFileIndex, ushort PageIndex, ushort ChunkIndex, ushort Unknown, uint PackedTileIndex );

	/// <summary>Identifies which layer/level/tile a flat tile really is.</summary>
	public readonly record struct PackedTile( uint Layer, uint Level, uint X, uint Y );

	public static GraniteTileSet Open( byte[] data )
	{
		ArgumentNullException.ThrowIfNull( data );

		if ( data.Length < 192 || BitConverter.ToUInt32( data, 0 ) != TileSetMagic )
			throw new InvalidDataException( "Not a Granite tile set." );

		var set = new GraniteTileSet( data )
		{
			Version = BitConverter.ToUInt32( data, 4 ),
			Id = new Guid( data.AsSpan( 12, 16 ) ),
			LayerCount = (int)BitConverter.ToUInt32( data, 28 ),
			LevelCount = (int)BitConverter.ToUInt32( data, 40 ),
			TileWidth = BitConverter.ToInt32( data, 52 ),
			TileHeight = BitConverter.ToInt32( data, 56 ),
			TileBorder = BitConverter.ToInt32( data, 60 ),
			PageSize = BitConverter.ToUInt32( data, 128 ),
			_flatTileCount = (int)BitConverter.ToUInt32( data, 68 ),
			_flatTileOffset = (int)BitConverter.ToUInt64( data, 72 ),
			_packedTileCount = (int)BitConverter.ToUInt32( data, 88 ),
			_packedTileOffset = (int)BitConverter.ToUInt64( data, 92 )
		};

		if ( set.LayerCount is <= 0 or > MaxLayers || set.LevelCount is <= 0 or > MaxLevels )
			throw new InvalidDataException( "Granite tile set has an implausible layer or level count." );

		set.ReadLayers( (int)BitConverter.ToUInt64( data, 32 ) );
		set.ReadLevels( (int)BitConverter.ToUInt64( data, 44 ) );
		set.ReadPageFiles( (int)BitConverter.ToUInt64( data, 136 ), (int)BitConverter.ToUInt32( data, 132 ) );
		set.ReadParameters( (int)BitConverter.ToUInt64( data, 160 ), (int)BitConverter.ToUInt32( data, 156 ) );

		return set;
	}

	void ReadLayers( int offset )
	{
		Layers = new Layer[LayerCount];

		for ( var i = 0; i < LayerCount; i++ )
		{
			var at = offset + i * 8;
			Layers[i] = new Layer( BitConverter.ToUInt32( _data, at ), BitConverter.ToUInt32( _data, at + 4 ) );
		}
	}

	void ReadLevels( int offset )
	{
		Levels = new Level[LevelCount];

		for ( var i = 0; i < LevelCount; i++ )
		{
			var at = offset + i * 16;
			Levels[i] = new Level(
				BitConverter.ToUInt32( _data, at ),
				BitConverter.ToUInt32( _data, at + 4 ),
				(long)BitConverter.ToUInt64( _data, at + 8 ) );
		}
	}

	void ReadPageFiles( int offset, int count )
	{
		PageFiles = new PageFile[count];

		for ( var i = 0; i < count; i++ )
		{
			var at = offset + i * 536;
			var nameBuffer = _data.AsSpan( at, 512 );
			var length = 0;
			while ( length + 1 < nameBuffer.Length && ( nameBuffer[length] != 0 || nameBuffer[length + 1] != 0 ) )
				length += 2;

			PageFiles[i] = new PageFile( Encoding.Unicode.GetString( nameBuffer[..length] ), BitConverter.ToUInt32( _data, at + 512 ) );
		}
	}

	void ReadParameters( int offset, int count )
	{
		var blocks = new Dictionary<uint, ParameterBlock>( count );

		for ( var i = 0; i < count; i++ )
		{
			var at = offset + i * 20;
			var block = new ParameterBlock(
				BitConverter.ToUInt32( _data, at ),
				BitConverter.ToUInt32( _data, at + 4 ),
				BitConverter.ToUInt32( _data, at + 8 ),
				(long)BitConverter.ToUInt64( _data, at + 12 ) );

			blocks[block.Id] = block;
		}

		Parameters = blocks;
	}

	/// <summary>The index of the page file that carries a GTex, matched by the hash in its name.</summary>
	public int FindPageFile( string gtexHash )
	{
		for ( var i = 0; i < PageFiles.Length; i++ )
		{
			if ( PageFiles[i].Name.Contains( gtexHash, StringComparison.OrdinalIgnoreCase ) )
				return i;
		}

		return -1;
	}

	/// <summary>Reads the compression names a parameter block declares (for example "BC3" and "lz77").</summary>
	public (string First, string Second) CompressionNames( ParameterBlock block )
	{
		if ( block.InfoOffset + 34 > _data.Length )
			return (string.Empty, string.Empty);

		var at = (int)block.InfoOffset + 2;
		return ( ReadAscii( at, 16 ), ReadAscii( at + 16, 16 ) );
	}

	string ReadAscii( int offset, int length )
	{
		var end = offset;
		while ( end < offset + length && _data[end] != 0 )
			end++;

		return Encoding.ASCII.GetString( _data, offset, end - offset );
	}

	/// <summary>The flat tile a level's grid entry points at; the grid stores one index per layer per tile.</summary>
	public FlatTile ReadFlatTile( int index )
	{
		if ( index < 0 || index >= _flatTileCount )
			throw new ArgumentOutOfRangeException( nameof( index ) );

		var at = _flatTileOffset + index * 12;

		return new FlatTile(
			BitConverter.ToUInt16( _data, at ),
			BitConverter.ToUInt16( _data, at + 2 ),
			BitConverter.ToUInt16( _data, at + 4 ),
			BitConverter.ToUInt16( _data, at + 6 ),
			BitConverter.ToUInt32( _data, at + 8 ) );
	}

	public PackedTile ReadPackedTile( int index )
	{
		if ( index < 0 || index >= _packedTileCount )
			throw new ArgumentOutOfRangeException( nameof( index ) );

		var value = BitConverter.ToUInt32( _data, _packedTileOffset + index * 4 );

		return new PackedTile( value & 0xF, ( value >> 4 ) & 0xF, value >> 20, ( value >> 8 ) & 0xFFF );
	}

#pragma warning restore CS8618

	/// <summary>The raw grid entry for a tile at a level: an index into the flat tile table.</summary>
	public uint ReadLevelTile( int level, int layer, int x, int y )
	{
		var info = Levels[level];
		var index = ( (long)y * info.TilesX + x ) * LayerCount + layer;

		return BitConverter.ToUInt32( _data, (int)info.TileIndicesOffset + (int)index * 4 );
	}
}
