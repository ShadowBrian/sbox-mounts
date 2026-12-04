using System;
using System.Text;

namespace BuddhaEngine;

public sealed class Fsb4Sample
{
	public Fsb4Archive Archive;
	public string Name;
	public long DataOffset;
	public int LengthBytes;
	public int SampleRate;
	public int Channels;
	public uint Mode;
	public bool IsMpeg => (Mode & 0x00000200u) != 0;
}

/// <summary>
/// Reads FMOD FSB4 soundbanks from Buddha engine games (<c>Win/Audio/**/*.fsb</c>).
/// Auto-detects plaintext vs encrypted banks; encrypted banks are decrypted on-demand using
/// the standard FSB4 bit-reverse + XOR key, supporting both full 80-byte sample headers and
/// <c>FSB_FORMAT_BASICHEADERS</c> streaming banks.
/// </summary>
public sealed class Fsb4Archive : IDisposable
{
	const uint ModeBasicHeaders = 0x02;
	static readonly byte[] DefaultKey = Encoding.ASCII.GetBytes( "DFm3t4lFTW" );
	static readonly byte[] Rev8 = BuildReverseLut();

	public string FilePath { get; }
	public List<Fsb4Sample> Samples { get; } = [];

	readonly Stream _stream;
	readonly object _readLock = new();
	readonly byte[] _key;
	bool _encrypted;

	Fsb4Archive( BaseFileSystem fs, string filePath, IReadOnlyList<string> externalNames, byte[] encryptionKey )
	{
		FilePath = filePath;
		_key = encryptionKey ?? DefaultKey;
		_stream = fs.OpenRead( filePath );
		ParseHeader( externalNames );
	}

	public static Fsb4Archive Open( BaseFileSystem fs, string filePath, IReadOnlyList<string> externalNames = null, byte[] encryptionKey = null )
		=> new( fs, filePath, externalNames, encryptionKey );

	public void Dispose() => _stream.Dispose();

	public byte[] ExtractSampleData( Fsb4Sample sample )
	{
		if ( sample.LengthBytes <= 0 )
			return [];

		var buf = new byte[sample.LengthBytes];
		lock ( _readLock )
		{
			_stream.Seek( sample.DataOffset, SeekOrigin.Begin );
			int read = 0;
			while ( read < buf.Length )
			{
				int n = _stream.Read( buf, read, buf.Length - read );
				if ( n <= 0 ) break;
				read += n;
			}
		}

		if ( _encrypted )
			DecryptInPlace( buf, sample.DataOffset );
		return buf;
	}

	void ParseHeader( IReadOnlyList<string> externalNames )
	{
		var hdr = new byte[48];
		_stream.Seek( 0, SeekOrigin.Begin );
		_stream.ReadExactly( hdr, 0, 48 );

		if ( hdr[0] == 'F' && hdr[1] == 'S' && hdr[2] == 'B' && hdr[3] == '4' )
		{
			_encrypted = false;
		}
		else if ( _key is { Length: > 0 } )
		{
			_encrypted = true;
			DecryptInPlace( hdr, 0 );
		}

		if ( hdr[0] != 'F' || hdr[1] != 'S' || hdr[2] != 'B' || hdr[3] != '4' )
			throw new InvalidDataException( $"Not a valid FSB4 bank: {FilePath}" );

		int numSamples = BitConverter.ToInt32( hdr, 4 );
		int shdrSize = BitConverter.ToInt32( hdr, 8 );
		uint mode = BitConverter.ToUInt32( hdr, 20 );
		bool basicHeaders = (mode & ModeBasicHeaders) != 0;

		if ( numSamples <= 0 || shdrSize <= 0 )
			return;

		var sh = new byte[shdrSize];
		_stream.ReadExactly( sh, 0, shdrSize );
		if ( _encrypted )
			DecryptInPlace( sh, 48 );

		long dataOffset = 48L + shdrSize;
		int off = 0;
		uint baseMode = 0x00000200u;
		int baseRate = 44100;
		int baseChannels = 1;

		for ( int i = 0; i < numSamples; i++ )
		{
			string name;
			int lenSamples;
			int lenBytes;
			uint smode;
			int freq;
			int channels;

			if ( i == 0 || !basicHeaders )
			{
				if ( off + 80 > sh.Length )
					break;

				int entrySize = BitConverter.ToUInt16( sh, off );
				if ( entrySize < 80 )
					entrySize = 80;

				name = ReadNullString( sh, off + 2, 30 );
				lenSamples = BitConverter.ToInt32( sh, off + 32 );
				lenBytes = BitConverter.ToInt32( sh, off + 36 );
				smode = BitConverter.ToUInt32( sh, off + 48 );
				freq = BitConverter.ToInt32( sh, off + 52 );
				channels = BitConverter.ToUInt16( sh, off + 62 );
				if ( channels <= 0 )
					channels = (smode & 0x00000040u) != 0 ? 2 : 1;
				if ( freq <= 0 )
					freq = 44100;

				if ( i == 0 )
				{
					baseMode = smode;
					baseRate = freq;
					baseChannels = channels;
				}

				off += entrySize;
			}
			else
			{
				if ( off + 8 > sh.Length )
					break;

				lenSamples = BitConverter.ToInt32( sh, off );
				lenBytes = BitConverter.ToInt32( sh, off + 4 );
				name = $"sample_{i:D5}";
				smode = baseMode;
				freq = baseRate;
				channels = baseChannels;
				off += 8;
			}

			if ( externalNames is not null && i < externalNames.Count && !string.IsNullOrEmpty( externalNames[i] ) )
				name = externalNames[i];

			Samples.Add( new Fsb4Sample
			{
				Archive = this,
				Name = name,
				DataOffset = dataOffset,
				LengthBytes = lenBytes,
				SampleRate = freq,
				Channels = channels,
				Mode = smode
			} );

			// FSB4 aligns each sample payload to a 32-byte boundary (mode 0x40 / 0x20).
			dataOffset = (dataOffset + lenBytes + 31L) & ~31L;
		}
	}

	void DecryptInPlace( byte[] data, long fileOffset )
	{
		int keyLen = _key.Length;
		for ( int i = 0; i < data.Length; i++ )
			data[i] = (byte)(Rev8[data[i]] ^ _key[(fileOffset + i) % keyLen]);
	}

	static string ReadNullString( byte[] buf, int offset, int maxLen )
	{
		int end = offset;
		int limit = Math.Min( buf.Length, offset + maxLen );
		while ( end < limit && buf[end] != 0 )
			end++;
		return Encoding.ASCII.GetString( buf, offset, end - offset ).Trim();
	}

	static byte[] BuildReverseLut()
	{
		var lut = new byte[256];
		for ( int i = 0; i < 256; i++ )
		{
			int v = i;
			int r = 0;
			for ( int b = 0; b < 8; b++ )
			{
				r = (r << 1) | (v & 1);
				v >>= 1;
			}
			lut[i] = (byte)r;
		}
		return lut;
	}
}
