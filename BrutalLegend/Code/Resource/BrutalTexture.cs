using System;
using System.Text;

namespace BrutalLegend;

/// <summary>
/// Loads a Brütal Legend <c>Texture</c> entry into an s&amp;box <see cref="Texture"/>.
/// A Buddha texture payload is a small engine header followed by a DDS image; we locate the DDS,
/// decode it to RGBA8, and upload with mipmaps.
/// </summary>
public sealed class BrutalTexture( BudhaEntry entry ) : ResourceLoader<BrutalLegendMount>
{
	protected override object Load()
	{
		return Host.GetOrLoadTexture( entry.FullPath );
	}

	/// <summary>Slices the DDS image out of a texture payload (strips the Buddha header).</summary>
	internal static byte[] ExtractDds( byte[] blob )
	{
		int off = IndexOf( blob, "DDS " );
		return off < 0 ? null : blob[off..];
	}

	internal static Texture BuildTexture( BudhaEntry entry )
	{
		var blob = entry.GetData();
		var dds = ExtractDds( blob );
		if ( dds is null || dds.Length < 128 )
			return null;

		int width = DdsDecoder.ReadWidth( dds );
		int height = DdsDecoder.ReadHeight( dds );
		var rgba = DdsDecoder.DecodeToRgba( dds );

		return Texture.Create( width, height )
			.WithData( rgba )
			.WithMips()
			.WithName( entry.FullPath )
			.Finish();
	}

	static int IndexOf( byte[] hay, string needle )
	{
		var n = Encoding.ASCII.GetBytes( needle );
		for ( int i = 0; i + n.Length <= hay.Length; i++ )
		{
			int k = 0;
			while ( k < n.Length && hay[i + k] == n[k] ) k++;
			if ( k == n.Length ) return i;
		}
		return -1;
	}
}
