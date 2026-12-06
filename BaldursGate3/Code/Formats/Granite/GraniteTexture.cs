using System;
using System.Text;

namespace BaldursGate3.Formats;

/// <summary>
/// Composes one GTex out of a Granite tile set into a DDS file. Tiles carry an 8-pixel border for
/// filtering, so only the 128×128 interior of each is copied; the atlas rectangle is derived from the
/// level-0 tiles the GTex's own page file references.
/// </summary>
internal static class GraniteTexture
{
	const int BlockBytes = 16;
	const int TileBlocks = 36;      // 144 / 4, border included
	const int BorderBlocks = 2;     // 8 / 4
	const int InteriorBlocks = 32;  // 128 / 4
	const int InteriorBytes = InteriorBlocks * BlockBytes;

	public static byte[] BuildDds( GraniteTileSet set, string gtexHash, int layer, Func<int, GranitePageFile> openPage )
	{
		if ( layer < 0 || layer >= set.LayerCount )
			return null;

		var pageIndex = set.FindPageFile( gtexHash );
		if ( pageIndex < 0 )
			throw new InvalidDataException( $"Tile set has no page file for GTex '{gtexHash}'." );

		var (minX, minY, maxX, maxY) = FindRect( set, pageIndex );
		if ( maxX < minX )
			throw new InvalidDataException( $"GTex '{gtexHash}' has no level-0 tiles." );

		var tilesX = maxX - minX + 1;
		var tilesY = maxY - minY + 1;
		var blocksX = tilesX * InteriorBlocks;
		var blocksY = tilesY * InteriorBlocks;
		var payload = new byte[blocksX * blocksY * BlockBytes];
		var pages = new Dictionary<int, GranitePageFile>();
		var tileBytes = TileBlocks * TileBlocks * BlockBytes;

		for ( var ty = 0; ty < tilesY; ty++ )
		{
			for ( var tx = 0; tx < tilesX; tx++ )
			{
				var grid = set.ReadLevelTile( 0, layer, minX + tx, minY + ty );
				if ( grid == 0xFFFFFFFF )
					continue;

				var flatIndex = (int)( grid & 0x7FFFFFFF );
				if ( flatIndex >= set.FlatTileCount )
					continue;

				var flat = set.ReadFlatTile( flatIndex );
				if ( flat.PageFileIndex == 0xffff )
					continue;

				if ( !pages.TryGetValue( flat.PageFileIndex, out var page ) )
					pages[flat.PageFileIndex] = page = openPage( flat.PageFileIndex );

				if ( page is null )
					continue;

				var tile = page.DecodeTile( flat.PageIndex, flat.ChunkIndex, tileBytes );

				for ( var by = 0; by < InteriorBlocks; by++ )
				{
					var source = ( ( by + BorderBlocks ) * TileBlocks + BorderBlocks ) * BlockBytes;
					var destination = ( ( ty * InteriorBlocks + by ) * blocksX + tx * InteriorBlocks ) * BlockBytes;
					Array.Copy( tile, source, payload, destination, InteriorBytes );
				}
			}
		}

		return BuildDdsFile( blocksX * 4, blocksY * 4, payload );
	}

	/// <summary>The atlas tile rectangle a GTex occupies, from the level-0 tiles its page file owns.</summary>
	static (int MinX, int MinY, int MaxX, int MaxY) FindRect( GraniteTileSet set, int pageIndex )
	{
		int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;

		for ( var i = 0; i < set.FlatTileCount; i++ )
		{
			var flat = set.ReadFlatTile( i );
			if ( flat.PageFileIndex != pageIndex || flat.PackedTileIndex >= 0xFFFFFFFF )
				continue;

			var packed = set.ReadPackedTile( (int)flat.PackedTileIndex );
			if ( packed.Level != 0 )
				continue;

			minX = Math.Min( minX, (int)packed.X );
			minY = Math.Min( minY, (int)packed.Y );
			maxX = Math.Max( maxX, (int)packed.X );
			maxY = Math.Max( maxY, (int)packed.Y );
		}

		return (minX, minY, maxX, maxY);
	}

	static byte[] BuildDdsFile( int width, int height, byte[] payload )
	{
		var header = new byte[128];
		Encoding.ASCII.GetBytes( "DDS " ).CopyTo( header, 0 );

		Write( header, 4, 124 );                  // dwSize
		Write( header, 8, 0x00081007 );           // caps | height | width | pixelformat | linearsize
		Write( header, 12, height );
		Write( header, 16, width );
		Write( header, 20, payload.Length );      // dwPitchOrLinearSize
		Write( header, 28, 1 );                   // dwMipMapCount
		Write( header, 76, 32 );                  // pixel format size
		Write( header, 80, 0x4 );                 // DDPF_FOURCC
		Encoding.ASCII.GetBytes( "DXT5" ).CopyTo( header, 84 );
		Write( header, 108, 0x1000 );             // DDSCAPS_TEXTURE

		var file = new byte[128 + payload.Length];
		header.CopyTo( file, 0 );
		payload.CopyTo( file, 128 );

		return file;
	}

	static void Write( byte[] target, int offset, int value )
	{
		target[offset] = (byte)value;
		target[offset + 1] = (byte)( value >> 8 );
		target[offset + 2] = (byte)( value >> 16 );
		target[offset + 3] = (byte)( value >> 24 );
	}
}
