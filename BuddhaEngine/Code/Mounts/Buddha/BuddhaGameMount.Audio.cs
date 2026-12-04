using System;
using System.Text;

namespace BuddhaEngine;

public abstract partial class BuddhaGameMount
{
	static readonly byte[] DefaultFsbKey = Encoding.ASCII.GetBytes( "DFm3t4lFTW" );

	readonly List<Fsb4Archive> _soundBanks = [];
	readonly Dictionary<string, List<Fsb4Sample>> _sfxByBank = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Fsb4Sample> _sfxByKey = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, List<Fsb4Sample>> _voicesBySpeaker = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Fsb4Sample> _voiceByCode = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, SoundFile> _soundCache = new( StringComparer.OrdinalIgnoreCase );

	static readonly string[] SkippedAudioDirs = ["French", "German", "Italian", "Spanish"];

	/// <summary>XOR key for encrypted FSB4 banks (auto-bypassed for plaintext FSB4 banks).</summary>
	protected virtual byte[] FsbEncryptionKey => DefaultFsbKey;

	protected virtual bool ShouldSkipAudioFile( string rel )
	{
		foreach ( var skip in SkippedAudioDirs )
		{
			if ( rel.Contains( skip, StringComparison.OrdinalIgnoreCase ) )
				return true;
		}
		return false;
	}

	protected virtual bool IsVoiceBank( string rel ) => false;

	protected virtual IReadOnlyList<string> LoadVoiceNames( string rel ) => null;

	void OpenAndRegisterAudio( MountContext context )
	{
		if ( _fileSystem is null || !_fileSystem.DirectoryExists( AudioDirectory ) )
			return;

		var fsbFiles = _fileSystem.FindFile( AudioDirectory, "*.fsb", true )
			.OrderBy( f => f, StringComparer.OrdinalIgnoreCase );

		foreach ( var rel in fsbFiles )
		{
			var norm = rel.Replace( '\\', '/' );
			if ( ShouldSkipAudioFile( norm ) )
				continue;

			var fullPath = $"{AudioDirectory}/{norm}";
			bool isVoiceBank = IsVoiceBank( norm );

			try
			{
				IReadOnlyList<string> externalNames = isVoiceBank ? LoadVoiceNames( norm ) : null;
				var bank = Fsb4Archive.Open( _fileSystem, fullPath, externalNames, FsbEncryptionKey );
				_soundBanks.Add( bank );

				if ( isVoiceBank )
				{
					IndexVoiceBank( bank );
				}
				else
				{
					RegisterSfxBank( context, norm, bank );
				}
			}
			catch ( Exception e )
			{
				Log.Warning( $"[{Ident}] Failed to open FSB4 {norm}: {e.Message}" );
			}
		}
	}

	void RegisterSfxBank( MountContext context, string relFsb, Fsb4Archive bank )
	{
		var bankPathNoExt = relFsb.EndsWith( ".fsb", StringComparison.OrdinalIgnoreCase )
			? relFsb[..^4]
			: relFsb;
		var bankStem = System.IO.Path.GetFileNameWithoutExtension( relFsb );

		if ( !_sfxByBank.TryGetValue( bankStem, out var bankList ) )
			_sfxByBank[bankStem] = bankList = [];

		var seenInBank = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );

		foreach ( var sample in bank.Samples )
		{
			if ( string.IsNullOrWhiteSpace( sample.Name ) )
				continue;

			var uniqueName = sample.Name;
			if ( seenInBank.TryGetValue( sample.Name, out int count ) )
			{
				seenInBank[sample.Name] = count + 1;
				uniqueName = $"{sample.Name}_{count + 1}";
			}
			else
			{
				seenInBank[sample.Name] = 1;
			}

			sample.Name = uniqueName;
			bankList.Add( sample );

			var key = $"sfx:{bankStem}/{uniqueName}";
			_sfxByKey.TryAdd( key, sample );

			context.Add( ResourceType.Sound, $"audio/{bankPathNoExt}/{uniqueName}", new BuddhaSound( sample ) );
		}
	}

	void IndexVoiceBank( Fsb4Archive bank )
	{
		foreach ( var sample in bank.Samples )
		{
			var code = sample.Name;
			if ( string.IsNullOrWhiteSpace( code ) || code.Length < 8 )
				continue;

			_voiceByCode.TryAdd( code, sample );

			var speaker = code[^4..];
			if ( !_voicesBySpeaker.TryGetValue( speaker, out var list ) )
				_voicesBySpeaker[speaker] = list = [];

			list.Add( sample );
		}
	}

	protected List<string> ParseWavebankWavNames( string wavebankEntryPath )
	{
		var entry = GetFile( wavebankEntryPath, "AudioWavebankData" );
		if ( entry is null )
			return null;

		try
		{
			var text = Encoding.ASCII.GetString( entry.GetData() );
			int start = text.IndexOf( "WavNames=[", StringComparison.Ordinal );
			if ( start < 0 )
				return null;
			start += "WavNames=[".Length;
			int end = text.IndexOf( ']', start );
			if ( end < 0 )
				return null;

			var raw = text[start..end];
			var names = new List<string>( 1024 );
			int pos = 0;
			while ( pos < raw.Length )
			{
				int comma = raw.IndexOf( ',', pos );
				if ( comma < 0 ) comma = raw.Length;
				var token = raw[pos..comma].Trim();
				names.Add( token );
				pos = comma + 1;
			}
			return names;
		}
		catch ( Exception e )
		{
			Log.Warning( $"[{Ident}] Failed to parse AudioWavebankData {wavebankEntryPath}: {e.Message}" );
			return null;
		}
	}

	/// <summary>
	/// Picks a random SFX key from <paramref name="bankName"/> whose sample name starts with any of <paramref name="prefixes"/>.
	/// </summary>
	internal string PickSfxKey( string bankName, params string[] prefixes )
	{
		if ( string.IsNullOrEmpty( bankName ) || prefixes is not { Length: > 0 }
			|| !_sfxByBank.TryGetValue( bankName, out var list ) || list.Count == 0 )
			return null;

		var matches = new List<Fsb4Sample>();
		foreach ( var s in list )
		{
			foreach ( var p in prefixes )
			{
				if ( s.Name.StartsWith( p, StringComparison.OrdinalIgnoreCase ) )
				{
					matches.Add( s );
					break;
				}
			}
		}

		if ( matches.Count == 0 )
			return null;

		var pick = matches[Game.Random.Int( 0, matches.Count - 1 )];
		return $"sfx:{bankName}/{pick.Name}";
	}

	/// <summary>
	/// Picks a random English voice line key for any of <paramref name="speakerCodes"/> matching <paramref name="linePrefixes"/>
	/// (falls back to any line by those speakers if no prefix matches).
	/// </summary>
	internal string PickVoiceKey( string[] speakerCodes, params string[] linePrefixes )
	{
		if ( speakerCodes is null || speakerCodes.Length == 0 )
			return null;

		var matched = new List<Fsb4Sample>();
		var fallback = new List<Fsb4Sample>();

		foreach ( var spk in speakerCodes )
		{
			if ( !_voicesBySpeaker.TryGetValue( spk, out var list ) )
				continue;

			foreach ( var s in list )
			{
				// Prefer concise combat/bark lines (under ~6 seconds / ~55 KB) over long cutscene monologues.
				if ( s.LengthBytes > 65000 )
					continue;

				fallback.Add( s );
				if ( linePrefixes is { Length: > 0 } )
				{
					foreach ( var p in linePrefixes )
					{
						if ( s.Name.StartsWith( p, StringComparison.OrdinalIgnoreCase ) )
						{
							matched.Add( s );
							break;
						}
					}
				}
			}
		}

		var pool = matched.Count > 0 ? matched : fallback;
		if ( pool.Count == 0 )
			return null;

		var pick = pool[Game.Random.Int( 0, pool.Count - 1 )];
		return $"vo:{pick.Name}";
	}

	internal SoundFile GetOrLoadSoundByKey( string key, bool loop = false )
	{
		if ( string.IsNullOrEmpty( key ) )
			return null;

		var cacheKey = loop ? key + "|loop" : key;
		lock ( _cacheLock )
		{
			if ( _soundCache.TryGetValue( cacheKey, out var cached ) )
				return cached;
		}

		Fsb4Sample sample = null;
		if ( key.StartsWith( "vo:", StringComparison.Ordinal ) )
		{
			_voiceByCode.TryGetValue( key[3..], out sample );
		}
		else if ( key.StartsWith( "sfx:", StringComparison.Ordinal ) )
		{
			_sfxByKey.TryGetValue( key, out sample );
		}

		if ( sample is null )
			return null;

		try
		{
			var suffix = loop ? "_loop.vsnd" : ".vsnd";
			var sf = BuddhaSound.BuildSound( $"mount://{Ident}/{key.Replace( ':', '/' )}{suffix}", sample, loop );
			if ( sf is not null )
			{
				lock ( _cacheLock )
					_soundCache[cacheKey] = sf;
			}
			return sf;
		}
		catch ( Exception e )
		{
			Log.Warning( $"[{Ident}] Sound load failed {key}: {e.Message}" );
			return null;
		}
	}

	void ShutdownAudio()
	{
		foreach ( var bank in _soundBanks )
			bank.Dispose();

		_soundBanks.Clear();
		_sfxByBank.Clear();
		_sfxByKey.Clear();
		_voicesBySpeaker.Clear();
		_voiceByCode.Clear();
		_soundCache.Clear();
	}
}
