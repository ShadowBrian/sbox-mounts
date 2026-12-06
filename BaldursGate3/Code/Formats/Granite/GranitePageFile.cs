using System;

namespace BaldursGate3.Formats;

/// <summary>
/// A Graphine Granite tile page file (<c>.gtp</c>). Page 0 starts with the GRAP header, further pages
/// start straight at their chunk table; each page is <see cref="GraniteTileSet.PageSize"/> bytes.
/// </summary>
internal sealed class GranitePageFile
{
	const uint PageMagic = 0x50415247; // "GRAP"

	readonly byte[] _data;
	readonly int _pageSize;
	readonly int _pageCount;
	readonly int[][] _chunkOffsets;

	public string Name { get; }

	GranitePageFile( string name, byte[] data, int pageSize, int[][] chunkOffsets )
	{
		Name = name;
		_data = data;
		_pageSize = pageSize;
		_pageCount = chunkOffsets.Length;
		_chunkOffsets = chunkOffsets;
	}

	public static GranitePageFile Open( string name, byte[] data, int pageSize )
	{
		ArgumentNullException.ThrowIfNull( data );

		if ( data.Length < 28 || BitConverter.ToUInt32( data, 0 ) != PageMagic )
			throw new InvalidDataException( $"'{name}' is not a Granite page file." );

		var pages = data.Length / pageSize;
		var offsets = new int[pages][];

		for ( var page = 0; page < pages; page++ )
		{
			// Page 0 carries the 24-byte GRAP header; later pages start straight at their chunk table.
			var start = page == 0 ? 24 : page * pageSize;
			var count = (int)BitConverter.ToUInt32( data, start );
			var table = new int[count];

			for ( var i = 0; i < count; i++ )
				table[i] = (int)BitConverter.ToUInt32( data, start + 4 + i * 4 );

			offsets[page] = table;
		}

		return new GranitePageFile( name, data, pageSize, offsets );
	}

	/// <summary>
	/// Decodes one tile chunk into raw BC3 blocks. The payload is FastLZ over 16-byte BC3 blocks;
	/// <paramref name="expectedSize"/> is the tile's full compressed texture size.
	/// </summary>
	public byte[] DecodeTile( int page, int chunk, int expectedSize )
	{
		if ( page < 0 || page >= _pageCount )
			throw new ArgumentOutOfRangeException( nameof( page ) );

		var offsets = _chunkOffsets[page];
		if ( chunk < 0 || chunk >= offsets.Length )
			throw new ArgumentOutOfRangeException( nameof( chunk ) );

		var pageStart = page * _pageSize;
		var at = pageStart + offsets[chunk];
		if ( at < 0 || at + 12 > _data.Length )
			throw new InvalidDataException( $"'{Name}' chunk {chunk} of page {page} header is out of range." );

		var codec = BitConverter.ToUInt32( _data, at );
		var size = (int)BitConverter.ToUInt32( _data, at + 8 );

		if ( size <= 0 || at + 12 + size > _data.Length )
			throw new InvalidDataException( $"'{Name}' chunk {chunk} of page {page} is out of range." );

		// Codec 0 is a uniform/constant tile (4-byte RGBA color).
		if ( codec == 0 )
			return FillConstantBc3( _data.AsSpan( at + 12, size ), expectedSize );

		// Some chunks also carry the tile's next mip; only the base tile is needed here.
		var decoded = FastLz.Decompress( _data.AsSpan( at + 12, size ), Math.Max( expectedSize, 64 * 1024 ) );

		if ( decoded.Length < expectedSize )
			throw new InvalidDataException( $"'{Name}' chunk {chunk} of page {page} decoded to {decoded.Length} of {expectedSize} bytes." );

		return decoded[..expectedSize];
	}

	static byte[] FillConstantBc3( ReadOnlySpan<byte> color, int expectedSize )
	{
		var result = new byte[expectedSize];
		if ( color.Length < 4 )
			return result;

		byte r = color[0], g = color[1], b = color[2], a = color[3];
		if ( r == 0 && g == 0 && b == 0 && a == 0 )
			return result;

		// Pack constant RGBA into one 16-byte BC3 block and repeat.
		ushort rgb565 = (ushort)( ( ( r >> 3 ) << 11 ) | ( ( g >> 2 ) << 5 ) | ( b >> 3 ) );
		Span<byte> block = stackalloc byte[16];
		block[0] = a;
		block[1] = a;
		// bytes 2..7 = 0 (all alpha indices = 0 -> alpha0)
		block[8] = (byte)rgb565;
		block[9] = (byte)( rgb565 >> 8 );
		block[10] = (byte)rgb565;
		block[11] = (byte)( rgb565 >> 8 );
		// bytes 12..15 = 0 (all color indices = 0 -> color0)

		for ( var i = 0; i + 16 <= result.Length; i += 16 )
			block.CopyTo( result.AsSpan( i, 16 ) );

		return result;
	}
}
