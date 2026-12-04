using System;

namespace BuddhaEngine;

/// <summary>
/// Base mount for Double Fine's Buddha engine games (Brütal Legend, Costume Quest, etc.).
/// Reads paired <c>.~h</c>/<c>.~p</c> packs from <see cref="PacksDirectory"/> and FMOD FSB4
/// soundbanks from <see cref="AudioDirectory"/>.
/// </summary>
public abstract partial class BuddhaGameMount : BaseGameMount
{
	public abstract long AppId { get; }
	public override long? SteamAppId => AppId;

	protected virtual string PacksDirectory => "Win/Packs";
	protected virtual string AudioDirectory => "Win/Audio";

	// Buddha (meters) -> s&box (inches, +X fwd, +Y left, +Z up)
	static readonly Rotation ModelRotation = new Angles( 0, 90, 90 ).ToRotation();
	internal static readonly Rotation ModelRotationInverse = ModelRotation.Inverse;

	internal static Vector3 ConvertPos( Vector3 v ) => ModelRotation * (v * 39.37f);
	internal static Vector3 ConvertDir( Vector3 v ) => (ModelRotation * v).Normal;
	internal static Rotation ConvertRotation( Rotation r ) => ModelRotation * r;
	internal static Rotation ConvertWorldRotation( Rotation r ) => ModelRotation * r * ModelRotationInverse;

	protected BaseFileSystem _fileSystem;
	readonly List<BudhaArchive> _archives = [];
	readonly List<BudhaEntry> _all = [];
	readonly Dictionary<string, BudhaEntry> _index = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Texture> _textureCache = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Material> _materialCache = new( StringComparer.OrdinalIgnoreCase );
	readonly object _cacheLock = new();
	Dictionary<string, string> _prototypeMeshes;

	protected virtual bool ShouldSkipPack( string fileName ) =>
		fileName.StartsWith( "_Unused", StringComparison.OrdinalIgnoreCase );

	protected virtual void OnMounting() { }

	protected virtual void RegisterExtraLevelEntries( MountContext context, BudhaEntry levelEntry ) { }

	protected virtual void RegisterGameAssets( MountContext context ) { }

	protected override void Initialize( InitializeContext context )
	{
		IsInstalled = false;
		IsMounted = false;
		_fileSystem = null;

		if ( !context.IsAppInstalled( AppId ) )
			return;

		_fileSystem = context.GetFileSystem( AppId );
		if ( _fileSystem is null || !_fileSystem.DirectoryExists( PacksDirectory ) )
			return;

		IsInstalled = true;
	}

	protected override Task Mount( MountContext context )
	{
		IsMounted = false;
		if ( _fileSystem is null )
			return Task.CompletedTask;

		OnMounting();
		OpenArchives();
		RegisterAssets( context );
		OpenAndRegisterAudio( context );

		IsMounted = true;
		return Task.CompletedTask;
	}

	void OpenArchives()
	{
		var files = _fileSystem.FindFile( PacksDirectory, "*.~h", false )
			.OrderBy( f => f, StringComparer.OrdinalIgnoreCase );

		foreach ( var file in files )
		{
			if ( ShouldSkipPack( file ) )
				continue;

			var headerPath = $"{PacksDirectory}/{file.Replace( '\\', '/' )}";
			try
			{
				var archive = BudhaArchive.Open( _fileSystem, headerPath );
				_archives.Add( archive );

				foreach ( var entry in archive.Files )
				{
					_all.Add( entry );
					_index[IndexKey( entry.FullPath, entry.TypeName )] = entry;
				}
			}
			catch ( Exception e )
			{
				Log.Warning( $"[{Ident}] Failed to open pack {file}: {e.Message}" );
			}
		}
	}

	void RegisterAssets( MountContext context )
	{
		foreach ( var entry in _all )
		{
			switch ( entry.TypeName.ToLowerInvariant() )
			{
				case "mesh":
					// Skip _lod1.._lod7 when a base LOD0 mesh exists (rendered at full detail).
					if ( BudhaEntry.TryGetLodBaseName( entry.FullPath, out var lodBase )
						&& _index.ContainsKey( IndexKey( lodBase, "mesh" ) ) )
						break;

					context.Add( ResourceType.Model, entry.FullPath, new BuddhaModel( entry ) );
					break;

				case "texture":
					context.Add( ResourceType.Texture, entry.FullPath, new BuddhaTexture( entry ) );
					break;

				case "material":
					context.Add( ResourceType.Material, entry.FullPath, new BuddhaMaterial( entry ) );
					break;

				case "leveldata":
					context.Add( ResourceType.Scene, entry.FullPath, new BuddhaMap( entry ) );
					RegisterExtraLevelEntries( context, entry );
					break;
			}
		}

		RegisterGameAssets( context );
	}

	internal bool HasFile( string name, string typeName ) =>
		_index.ContainsKey( IndexKey( name, typeName ) );

	/// <summary>Look up a file by logical name and file-type name (both case-insensitive).</summary>
	internal BudhaEntry GetFile( string name, string typeName )
	{
		return _index.TryGetValue( IndexKey( name, typeName ), out var entry ) ? entry : null;
	}

	/// <summary>Enumerate entries whose path starts with <paramref name="prefix"/> and whose type matches. An empty prefix matches all.</summary>
	internal IEnumerable<BudhaEntry> GetFilesUnder( string prefix, string typeName )
	{
		prefix = (prefix ?? "").Replace( '\\', '/' );
		foreach ( var entry in _all )
		{
			if ( !string.Equals( entry.TypeName, typeName, StringComparison.OrdinalIgnoreCase ) )
				continue;

			if ( prefix.Length == 0 || entry.FullPath.Replace( '\\', '/' ).StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) )
				yield return entry;
		}
	}

	internal Texture GetOrLoadTexture( string name )
	{
		if ( string.IsNullOrEmpty( name ) )
			return null;

		var key = name.Replace( '\\', '/' );
		lock ( _cacheLock )
		{
			if ( _textureCache.TryGetValue( key, out var cached ) )
				return cached;
		}

		var entry = GetFile( key, "Texture" );
		if ( entry is null )
			return null;

		try
		{
			var tex = BuddhaTexture.BuildTexture( entry );
			if ( tex is not null )
			{
				lock ( _cacheLock )
					_textureCache[key] = tex;
			}
			return tex;
		}
		catch ( Exception e )
		{
			Log.Warning( $"[{Ident}] Texture {name}: {e.Message}" );
			return null;
		}
	}

	internal Material GetOrLoadMaterial( string name )
	{
		if ( string.IsNullOrEmpty( name ) )
			return null;

		var key = name.Replace( '\\', '/' );
		lock ( _cacheLock )
		{
			if ( _materialCache.TryGetValue( key, out var cached ) )
				return cached;
		}

		var entry = GetFile( key, "Material" );
		var mat = BuddhaMaterial.BuildMaterial( this, key, entry );
		if ( mat is not null )
		{
			lock ( _cacheLock )
				_materialCache[key] = mat;
		}
		return mat;
	}

	internal string GetPrototypeMesh( string protoName )
	{
		if ( string.IsNullOrWhiteSpace( protoName ) )
			return null;

		var map = EnsurePrototypeMeshes();
		return map.TryGetValue( protoName, out var mesh ) ? mesh : null;
	}

	Dictionary<string, string> EnsurePrototypeMeshes()
	{
		lock ( _cacheLock )
		{
			if ( _prototypeMeshes is not null )
				return _prototypeMeshes;

			var directMesh = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			var parentOf = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );

			foreach ( var protoEntry in GetFilesUnder( "", "PrototypeResource" ) )
			{
				string text;
				try { text = System.Text.Encoding.ASCII.GetString( protoEntry.GetData() ); }
				catch { continue; }

				ParsePrototypeFile( text, directMesh, parentOf );
			}

			var resolved = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			foreach ( var name in parentOf.Keys.Concat( directMesh.Keys ).Distinct( StringComparer.OrdinalIgnoreCase ) )
			{
				string cur = name;
				int guard = 0;
				while ( cur is not null && guard++ < 16 )
				{
					if ( directMesh.TryGetValue( cur, out var mesh ) )
					{
						resolved[name] = mesh;
						break;
					}
					parentOf.TryGetValue( cur, out cur );
				}
			}

			_prototypeMeshes = resolved;
			return _prototypeMeshes;
		}
	}

	void ParsePrototypeFile( string text, Dictionary<string, string> directMesh, Dictionary<string, string> parentOf )
	{
		int search = 0;
		while ( true )
		{
			int idx = text.IndexOf( "Prototype ", search, StringComparison.Ordinal );
			if ( idx < 0 )
				break;

			int brace = text.IndexOf( '{', idx + 10 );
			if ( brace < 0 )
				break;

			var header = text[(idx + 10)..brace].Trim();
			string protoName = header;
			string parentName = null;
			int colon = header.IndexOf( ':' );
			if ( colon > 0 )
			{
				protoName = header[..colon].Trim();
				parentName = header[(colon + 1)..].Trim();
			}

			// Find matching closing brace for this Prototype block.
			int depth = 1;
			int p = brace + 1;
			while ( p < text.Length && depth > 0 )
			{
				if ( text[p] == '{' ) depth++;
				else if ( text[p] == '}' ) depth--;
				p++;
			}

			search = p;
			if ( string.IsNullOrEmpty( protoName ) )
				continue;

			if ( !string.IsNullOrEmpty( parentName ) )
				parentOf[protoName] = parentName;

			var body = text[brace..p];
			int msIdx = body.IndexOf( "MeshSet", StringComparison.OrdinalIgnoreCase );
			if ( msIdx < 0 )
				continue;

			int at = body.IndexOf( '@', msIdx );
			if ( at < 0 || at - msIdx > 16 )
				continue;

			int semi = body.IndexOf( ';', at + 1 );
			if ( semi < 0 || semi - at > 256 )
				continue;

			var meshPath = NormalizeMeshPath( body[(at + 1)..semi] );
			if ( GetFile( meshPath, "Mesh" ) is not null )
				directMesh[protoName] = meshPath;
		}
	}

	internal static string NormalizeMeshPath( string path )
	{
		path = path.Trim().Replace( '\\', '/' );
		if ( path.EndsWith( ".dae", StringComparison.OrdinalIgnoreCase ) )
			return path[..^4];
		if ( path.EndsWith( ".mesh", StringComparison.OrdinalIgnoreCase ) )
			return path[..^5];
		return path;
	}

	static string IndexKey( string name, string typeName ) =>
		(name ?? "").Replace( '\\', '/' ).ToLowerInvariant() + "|" + (typeName ?? "").ToLowerInvariant();

	protected override void Shutdown()
	{
		ShutdownAudio();

		foreach ( var archive in _archives )
			archive.Dispose();

		_archives.Clear();
		_all.Clear();
		_index.Clear();
		_textureCache.Clear();
		_materialCache.Clear();
		_prototypeMeshes = null;
		_fileSystem = null;
		IsMounted = false;
		base.Shutdown();
	}
}
