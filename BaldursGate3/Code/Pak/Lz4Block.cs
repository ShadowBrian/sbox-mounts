using System;

namespace BaldursGate3.Pak;

/// <summary>
/// Decoder for the LZ4 block format, which Larian uses for package file tables and
/// compressed file bodies. Only the block sequence encoding is needed here.
/// </summary>
internal static class Lz4Block
{
	/// <summary>Decodes <paramref name="source"/> into <paramref name="destination"/>, returning the bytes written.</summary>
	public static int Decompress( ReadOnlySpan<byte> source, Span<byte> destination )
	{
		int read = 0, written = 0;

		while ( read < source.Length )
		{
			var token = source[read++];
			var literals = token >> 4;

			if ( literals == 15 )
				literals += ReadLength( source, ref read );

			if ( literals > source.Length - read || literals > destination.Length - written )
				throw new InvalidDataException( "Truncated LZ4 literal run." );

			source.Slice( read, literals ).CopyTo( destination[written..] );
			read += literals;
			written += literals;

			// The last sequence of a block holds literals only.
			if ( read == source.Length )
				break;

			if ( read + 2 > source.Length )
				throw new InvalidDataException( "Truncated LZ4 match offset." );

			var offset = source[read] | ( source[read + 1] << 8 );
			read += 2;

			if ( offset == 0 || offset > written )
				throw new InvalidDataException( "Invalid LZ4 match offset." );

			var length = ( token & 0x0f ) + 4;
			if ( ( token & 0x0f ) == 15 )
				length += ReadLength( source, ref read );

			if ( length > destination.Length - written )
				throw new InvalidDataException( "LZ4 match overruns the destination." );

			// Matches may overlap the bytes they produce, so copy one at a time.
			var from = written - offset;
			for ( var i = 0; i < length; i++ )
				destination[written++] = destination[from++];
		}

		return written;
	}

	/// <summary>Reads an LZ4 length continuation: bytes summing until one is below 255.</summary>
	static int ReadLength( ReadOnlySpan<byte> source, ref int read )
	{
		var length = 0;
		byte next;
		do
		{
			if ( read >= source.Length )
				throw new InvalidDataException( "Truncated LZ4 length." );

			next = source[read++];
			length += next;
		} while ( next == 255 );

		return length;
	}
}
