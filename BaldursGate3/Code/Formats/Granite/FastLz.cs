using System;

namespace BaldursGate3.Formats;

/// <summary>
/// FastLZ (v0.1.0) decompression. Granite stores BCn tile payloads in this stream; the level is the
/// top three bits of the first byte and that byte's low five bits are already the first control.
/// </summary>
internal static class FastLz
{
	public static byte[] Decompress( ReadOnlySpan<byte> input, int capacity )
	{
		if ( input.Length == 0 )
			throw new InvalidDataException( "Empty FastLZ stream." );

		var output = new byte[capacity];
		var ip = 0;
		var op = 0;
		var level = ( input[0] >> 5 ) + 1;
		var ctrl = input[ip++] & 31;

		while ( true )
		{
			if ( ctrl >= 32 )
			{
				var len = ( ctrl >> 5 ) - 1;
				var offset = ( ctrl & 31 ) << 8;

				if ( len == 6 )
				{
					if ( level == 2 )
					{
						// Level 2 adds one or more length bytes.
						int code;
						do
						{
							code = input[ip++];
							len += code;
						} while ( code == 255 );
					}
					else
					{
						len += input[ip++];
					}
				}

				var codeByte = input[ip++];
				offset += codeByte;
				var source = op - offset - 1;

				// FastLZ level 2 uses an extended 16-bit distance when ofs == 31<<8 and code == 255.
				if ( level == 2 && offset == 8191 )
				{
					var ext = ( input[ip++] << 8 ) | input[ip++];
					source = op - ext - 8191;
				}

				if ( source < 0 )
					throw new InvalidDataException( "FastLZ match reaches before the output." );

				var count = len + 3;
				if ( op + count > output.Length )
					throw new InvalidDataException( "FastLZ match overruns the output." );

				// Matches may overlap the bytes they produce, so copy one at a time.
				for ( var i = 0; i < count; i++ )
					output[op++] = output[source++];
			}
			else
			{
				var count = ctrl + 1;
				if ( ip + count > input.Length || op + count > output.Length )
					throw new InvalidDataException( "FastLZ literal run is truncated." );

				input.Slice( ip, count ).CopyTo( output.AsSpan( op ) );
				ip += count;
				op += count;
			}

			if ( ip >= input.Length || op >= output.Length )
				break;

			ctrl = input[ip++];
		}

		return output[..op];
	}
}
