using System;

namespace BrutalLegend;

/// <summary>
/// Loads an <see cref="Fsb4Sample"/> into an s&amp;box <see cref="SoundFile"/> (MP3 or PCM16).
/// </summary>
public sealed class BrutalSound( Fsb4Sample sample ) : ResourceLoader<BrutalLegendMount>
{
	protected override object Load() => BuildSound( Path, sample );

	internal static SoundFile BuildSound( string resourcePath, Fsb4Sample sample, bool loop = false )
	{
		if ( sample is null || sample.LengthBytes <= 0 )
			return null;

		var bytes = sample.Archive.ExtractSampleData( sample );
		if ( bytes.Length == 0 )
			return null;

		if ( sample.IsMpeg )
		{
			int trimmed = TrimTrailingZeroPadding( bytes );
			if ( trimmed <= 4 )
				return null;

			return SoundFile.FromMp3( resourcePath, bytes.AsSpan( 0, trimmed ), new SoundFile.LoadOptions { Loop = loop } );
		}

		return SoundFile.FromPcm( resourcePath, bytes, new SoundFile.PcmOptions
		{
			Channels = Math.Clamp( sample.Channels, 1, 2 ),
			Rate = (uint)Math.Clamp( sample.SampleRate, 8000, 96000 ),
			Loop = loop
		} );
	}

	/// <summary>
	/// Strips trailing zero padding bytes added by FMOD FSB4 sample alignment while preserving
	/// valid MPEG frames.
	/// </summary>
	static int TrimTrailingZeroPadding( byte[] data )
	{
		int end = data.Length;
		while ( end > 4 && data[end - 1] == 0 )
			end--;
		return end;
	}
}
