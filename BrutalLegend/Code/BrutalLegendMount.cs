using System;

namespace BrutalLegend;

/// <summary>
/// Mounting implementation for Brütal Legend (Steam app 225260).
/// Reads paired <c>.~h</c>/<c>.~p</c> Buddha engine packs from <c>Win/Packs</c>.
/// </summary>
public sealed partial class BrutalLegendMount : BaseGameMount
{
	internal static BrutalLegendMount Current { get; private set; }

	public override string Ident => "brutal_legend";
	public override string Title => "Brütal Legend";

	const long AppId = 225260;
	const string PacksDirectory = "Win/Packs";
	const string AudioDirectory = "Win/Audio";

	public override long? SteamAppId => AppId;

	// Buddha (meters) -> s&box (inches, +X fwd, +Y left, +Z up)
	static readonly Rotation ModelRotation = new Angles( 0, 90, 90 ).ToRotation();
	internal static readonly Rotation ModelRotationInverse = ModelRotation.Inverse;

	internal static Vector3 ConvertPos( Vector3 v ) => ModelRotation * (v * 39.37f);
	internal static Vector3 ConvertDir( Vector3 v ) => (ModelRotation * v).Normal;
	internal static Rotation ConvertRotation( Rotation r ) => ModelRotation * r;
	internal static Rotation ConvertWorldRotation( Rotation r ) => ModelRotation * r * ModelRotationInverse;

	BaseFileSystem _fileSystem;
	readonly List<BudhaArchive> _archives = [];
	readonly List<BudhaEntry> _all = [];
	readonly Dictionary<string, BudhaEntry> _index = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Texture> _textureCache = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Material> _materialCache = new( StringComparer.OrdinalIgnoreCase );
	readonly object _cacheLock = new();
	Dictionary<string, string> _prototypeMeshes;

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

		Current = this;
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
				Log.Warning( $"Failed to open pack {file}: {e.Message}" );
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

					context.Add( ResourceType.Model, entry.FullPath, new BrutalModel( entry ) );
					break;

				case "texture":
					context.Add( ResourceType.Texture, entry.FullPath, new BrutalTexture( entry ) );
					break;

				case "material":
					context.Add( ResourceType.Material, entry.FullPath, new BrutalMaterial( entry ) );
					break;

				case "leveldata":
					context.Add( ResourceType.Scene, entry.FullPath, new BrutalMap( entry ) );
					if ( entry.FullPath.Equals( "worlds/continent3/continent3", StringComparison.OrdinalIgnoreCase ) )
						RegisterContinentLandmarks( context, entry );
					break;
			}
		}

		RegisterNpcs( context );
		RegisterVehicles( context );
	}

	void RegisterNpcs( MountContext context )
	{
		foreach ( var def in BrutalNpcCatalog.All )
		{
			if ( !_index.ContainsKey( IndexKey( def.ModelPath, "mesh" ) ) )
				continue;

			var loader = new BrutalNpcPrefab( def );
			loader.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, $"entities/npcs/{def.Id}.prefab", loader );
		}
	}

	void RegisterVehicles( MountContext context )
	{
		foreach ( var def in BrutalVehicleCatalog.All )
		{
			if ( !_index.ContainsKey( IndexKey( def.ModelPath, "mesh" ) ) )
				continue;

			var loader = new BrutalVehiclePrefab( def );
			loader.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, $"entities/vehicles/{def.Id}.prefab", loader );
		}
	}

	static void RegisterContinentLandmarks( MountContext context, BudhaEntry continentEntry )
	{
		context.Add( ResourceType.Scene, "worlds/continent3/bladehenge", new BrutalMap( continentEntry, new TileRegion( -5, -1, -5, -1 ) ) );
		context.Add( ResourceType.Scene, "worlds/continent3/pleasure_tower", new BrutalMap( continentEntry, new TileRegion( -2, 2, -7, -3 ) ) );
		context.Add( ResourceType.Scene, "worlds/continent3/temple_of_ormagoden", new BrutalMap( continentEntry, new TileRegion( -7, -3, 2, 6 ) ) );
		context.Add( ResourceType.Scene, "worlds/continent3/dry_ice_mines", new BrutalMap( continentEntry, new TileRegion( 1, 5, -6, -2 ) ) );
		context.Add( ResourceType.Scene, "worlds/continent3/sea_of_black_tears", new BrutalMap( continentEntry, new TileRegion( 1, 5, -5, -1 ) ) );
		context.Add( ResourceType.Scene, "worlds/continent3/jungle", new BrutalMap( continentEntry, new TileRegion( 0, 4, -8, -4 ) ) );
	}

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
			var tex = BrutalTexture.BuildTexture( entry );
			if ( tex is not null )
			{
				lock ( _cacheLock )
					_textureCache[key] = tex;
			}
			return tex;
		}
		catch ( Exception e )
		{
			Log.Warning( $"Texture {name}: {e.Message}" );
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
		var mat = BrutalMaterial.BuildMaterial( this, key, entry );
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
		if ( Current == this )
			Current = null;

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
