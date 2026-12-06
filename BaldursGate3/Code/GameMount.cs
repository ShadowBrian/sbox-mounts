using System;
using BaldursGate3.Formats;
using BaldursGate3.Pak;

namespace BaldursGate3;

/// <summary>
/// Mounts Baldur's Gate 3's <c>Data/*.pak</c> packages. The package format is Larian's
/// LSPK; this project currently only catalogues what the packages contain.
/// </summary>
public partial class GameMount : BaseGameMount
{
	const long appId = 1086940;

	public override string Ident => "bg3";
	public override string Title => "Baldur's Gate 3";
	public override long? SteamAppId => appId;

	/// <summary>Read-only filesystem rooted at the game's install directory.</summary>
	internal BaseFileSystem FileSystem { get; private set; }

	List<LspkArchive> _paks = [];
	Dictionary<string, PakEntry> _files = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Split archives ship their parts beside the main package (Textures_1.pak, ...).</summary>
	static readonly System.Text.RegularExpressions.Regex SplitPartName = new( @"_\d+\.pak$", System.Text.RegularExpressions.RegexOptions.IgnoreCase );

	Dictionary<string, Texture> _textures = new( StringComparer.OrdinalIgnoreCase );
	Dictionary<string, bool> _textureAlpha = new( StringComparer.OrdinalIgnoreCase );
	Dictionary<string, string> _textureByName;
	Dictionary<string, string[]> _textureByPrefix;
	Dictionary<string, string> _pageFilesByName = new( StringComparer.OrdinalIgnoreCase );
	Dictionary<string, GraniteTileSet> _tileSets = new( StringComparer.OrdinalIgnoreCase );
	Dictionary<string, Texture> _gtexTextures = new( StringComparer.OrdinalIgnoreCase );
	Dictionary<string, Material> _materials = new( StringComparer.OrdinalIgnoreCase );
	Dictionary<string, Gr2Animation> _animations = new( StringComparer.OrdinalIgnoreCase );
	Dictionary<string, Dictionary<string, string>> _templateTextures = new( StringComparer.OrdinalIgnoreCase );
	object _contentBankLock = new();
	ContentBank _contentBank;
	Texture _skinDiffuseWarp;

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( appId ) )
			return;

		// The engine resolves the install directory and hands back a read-only view of it.
		FileSystem = context.GetFileSystem( appId );
		IsInstalled = FileSystem is not null;
	}

	protected override Task Mount( MountContext context )
	{
		Log.Info( $"[bg3] Mount starting (installed={IsInstalled}, fs={( FileSystem is null ? "null" : "ok" )})." );

		if ( !IsInstalled )
			return Task.CompletedTask;

		if ( FileSystem is null )
		{
			// Hot reload drops the mounted file system; a fresh editor start restores it.
			Log.Warning( "[bg3] File system unavailable after a hot reload - restart the editor to mount." );
			return Task.CompletedTask;
		}

		// A hot reload can leave newly added collections unset, so ensure they exist.
		_paks ??= [];
		_files ??= new( StringComparer.OrdinalIgnoreCase );
		_textures ??= new( StringComparer.OrdinalIgnoreCase );
		_textureAlpha ??= new( StringComparer.OrdinalIgnoreCase );
		_pageFilesByName ??= new( StringComparer.OrdinalIgnoreCase );
		_tileSets ??= new( StringComparer.OrdinalIgnoreCase );
		_gtexTextures ??= new( StringComparer.OrdinalIgnoreCase );
		_materials ??= new( StringComparer.OrdinalIgnoreCase );
		_animations ??= new( StringComparer.OrdinalIgnoreCase );
		_templateTextures ??= new( StringComparer.OrdinalIgnoreCase );
		_contentBankLock ??= new();

		try
		{
		var packages = FileSystem.FindFile( "Data", "*", true )
			.Where( name => name.EndsWith( ".pak", StringComparison.OrdinalIgnoreCase ) )
			// Split archives list their parts as files beside the main package; the part opener
			// handles those, so opening each part as its own package only produces noise.
			.Where( name => !SplitPartName.IsMatch( name ) )
			.Select( name => $"Data/{name}" )
			.OrderBy( path => path, StringComparer.OrdinalIgnoreCase )
			.ToArray();

		Log.Info( $"[bg3] Mount: {packages.Length} packages." );

		foreach ( var package in packages )
			LoadPackage( package );

		// Priority decides who wins a path collision, so merge low priority first.
		_paks.Sort( ( a, b ) => a.Priority != b.Priority ? a.Priority.CompareTo( b.Priority ) : string.CompareOrdinal( a.FileName, b.FileName ) );
		_files.Clear();
		_contentBank = null;
		foreach ( var pak in _paks )
			foreach ( var entry in pak.Files.Values )
				_files[entry.Path] = entry;

		_textureByName = BuildTextureIndex();
		IndexGraniteFiles();

		RegisterResources( context );
		ReportInventory();
		IsMounted = _paks.Count > 0;
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[bg3] Mount failed: {ex}" );
		}

		return Task.CompletedTask;
	}

	/// <summary>Registers the meshes the packages hold; animation files are not models.</summary>
	/// <summary>Resource paths are plain ASCII: the engine's index rejects quotes, spaces and unicode.</summary>
	static bool IsResourcePath( string path )
	{
		foreach ( var c in path )
		{
			if ( c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' )
				continue;

			if ( c is '_' or '-' or '.' or '/' )
				continue;

			return false;
		}

		return true;
	}

	void RegisterResources( MountContext context )
	{
		var models = 0;
		var skipped = 0;
		var registered = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

		foreach ( var path in _files.Keys )
		{
			if ( !path.EndsWith( ".gr2", StringComparison.OrdinalIgnoreCase ) )
				continue;

			if ( !path.Contains( "/Resources/", StringComparison.OrdinalIgnoreCase ) )
				continue;

			// Animation clips live directly under /_Anims/ without /Resources/; files under
			// /_Anims/.../Resources/ are character and creature head/body meshes and should be kept.
			if ( path.Contains( "Animations/", StringComparison.OrdinalIgnoreCase )
				|| path.Contains( "/_PROP_ANIM/", StringComparison.OrdinalIgnoreCase )
				|| path.Contains( "/Effects/", StringComparison.OrdinalIgnoreCase )
				|| path.Contains( "/VFX_", StringComparison.OrdinalIgnoreCase )
				|| path.Contains( "/_Reference/", StringComparison.OrdinalIgnoreCase )
				|| Path.GetFileName( path ).StartsWith( "Proxy_", StringComparison.OrdinalIgnoreCase ) )
				continue;

			var virtualPath = ToVirtualModelPath( path );
			if ( !IsResourcePath( virtualPath ) )
			{
				skipped++;
				continue;
			}

			if ( !registered.Add( virtualPath ) )
				continue;

			context.Add( ResourceType.Model, virtualPath, new Gr2ModelLoader( path ) );
			models++;
		}

		Log.Info( $"[bg3] Registered {models:N0} models ({skipped:N0} paths the engine cannot index)." );
	}

	/// <summary>
	/// Flattens Larian's split module roots (<c>Generated/Public/{Shared,SharedDev,GustavX}/Assets/</c>),
	/// merges <c>_Anims</c> heads with <c>_Models</c> bodies, promotes <c>Creatures/</c> to top-level,
	/// and strips redundant <c>Resources/</c> folders so the Asset Browser is clean and browsable.
	/// </summary>
	static string ToVirtualModelPath( string pakPath )
	{
		var path = pakPath;

		// Strip "Generated/Public/<Module>/Assets/" or "Public/<Module>/Assets/"
		var assetsIdx = path.IndexOf( "/Assets/", StringComparison.OrdinalIgnoreCase );
		if ( assetsIdx >= 0 )
			path = path[( assetsIdx + "/Assets/".Length )..];

		var parts = path.Split( '/', StringSplitOptions.RemoveEmptyEntries );
		var clean = new List<string>( parts.Length );

		for ( var i = 0; i < parts.Length; i++ )
		{
			var seg = parts[i];
			var isFile = i == parts.Length - 1;

			if ( !isFile )
			{
				// Drop noisy wrapper folders.
				if ( seg.Equals( "Resources", StringComparison.OrdinalIgnoreCase )
					|| seg.Equals( "_Models", StringComparison.OrdinalIgnoreCase )
					|| seg.Equals( "_Anims", StringComparison.OrdinalIgnoreCase ) )
					continue;

				// Strip leading underscores from folder names (_Creatures -> Creatures, _Male -> Male, _Hair -> Hair).
				seg = seg.TrimStart( '_' );
				if ( seg.Length == 0 )
					continue;
			}

			clean.Add( seg );
		}

		// Promote Characters/Creatures/... to top-level Creatures/...
		if ( clean.Count >= 2
			&& clean[0].Equals( "Characters", StringComparison.OrdinalIgnoreCase )
			&& clean[1].Equals( "Creatures", StringComparison.OrdinalIgnoreCase ) )
		{
			clean.RemoveAt( 0 );
		}

		return string.Join( '/', clean );
	}

	/// <summary>Drops the packages and their streams when the mount is disabled, refreshed or removed.</summary>
	protected override void Shutdown()
	{
		foreach ( var pak in _paks )
			pak.Dispose();

		_paks.Clear();
		_files.Clear();
		_contentBank = null;
		_textures.Clear();
		_textureAlpha.Clear();
		_materials.Clear();
		_animations.Clear();
		_templateTextures.Clear();
		_gtexTextures.Clear();
		_tileSets.Clear();
		_pageFilesByName.Clear();
		_contentBank = null;
		_textureByName = null;
		_textureByPrefix = null;
		base.Shutdown();
	}

	void LoadPackage( string path )
	{
		try
		{
			var main = FileSystem.OpenRead( path );
			if ( main is null )
			{
				Log.Warning( $"[bg3] Cannot open {path}." );
				return;
			}

			_paks.Add( LspkArchive.Open( main, Path.GetFileName( path ), part => FileSystem.OpenRead( PartPath( path, part ) ) ) );
		}
		catch ( Exception ex ) when ( ex is InvalidDataException or NotSupportedException or IOException )
		{
			Log.Warning( $"[bg3] Skipping {path}: {ex.Message}" );
		}
	}

	static string PartPath( string path, int part )
	{
		var name = $"{Path.GetFileNameWithoutExtension( path )}_{part}{Path.GetExtension( path )}";
		var directory = Path.GetDirectoryName( path );
		return string.IsNullOrEmpty( directory ) ? name : $"{directory.Replace( '\\', '/' )}/{name}";
	}

	/// <summary>Whether any mounted package holds the given path (forward slashes, case insensitive).</summary>
	public bool Contains( string path ) => path is not null && _files.ContainsKey( path );

	/// <summary>Reads a packaged file, or null if no package holds it.</summary>
	public byte[] ReadFile( string path )
	{
		if ( path is null )
			return null;

		// Packages are sorted low priority first, so the last match wins.
		for ( var i = _paks.Count - 1; i >= 0; i-- )
		{
			if ( _paks[i].Files.TryGetValue( path, out var entry ) )
				return _paks[i].Read( entry );
		}

		return null;
	}

	/// <summary>
	/// Finds a texture that sits beside a model: the same folder and base name with one of the
	/// given suffixes, falling back to any folder that has that file name.
	/// </summary>
	internal string FindTexture( string modelPath, params string[] suffixes )
	{
		var basePath = modelPath[..^Path.GetExtension( modelPath ).Length];
		var fileName = Path.GetFileNameWithoutExtension( modelPath );

		foreach ( var suffix in suffixes )
		{
			var candidate = $"{basePath}{suffix}.DDS";
			if ( _files.ContainsKey( candidate ) )
				return candidate;
		}


		foreach ( var suffix in suffixes )
		{
			if ( _textureByName.TryGetValue( $"{fileName}{suffix}.DDS", out var found ) && !IsLowTexture( found ) )
				return found;
		}

		// Meshes are often named after their variants ("..._Socketed_A") while the maps use the
		// asset's base name ("..._BM"), so fall back to the longest shared name prefix.
		var stem = fileName.ToLowerInvariant();
		var key = stem[..Math.Min( 12, stem.Length )];
		if ( !_textureByPrefix.TryGetValue( key, out var candidates ) )
			return null;

		string best = null;
		var bestLength = 8;

		foreach ( var candidate in candidates )
		{
			if ( IsLowTexture( candidate ) )
				continue;

			foreach ( var suffix in suffixes )
			{
				if ( suffix.Length == 0 || !candidate.EndsWith( $"{suffix}.DDS", StringComparison.OrdinalIgnoreCase ) )
					continue;

				var other = Path.GetFileName( candidate ).ToLowerInvariant();
				var common = 0;
				while ( common < stem.Length && common < other.Length && stem[common] == other[common] )
					common++;

				if ( common > bestLength )
				{
					best = candidate;
					bestLength = common;
				}
			}
		}

		return best;
	}

	/// <summary>Lazily builds the exact VisualBank / MaterialBank / TextureBank index from Content _merged.lsf files.</summary>
	internal ContentBank EnsureContentBank()
	{
		if ( _contentBank is not null && ( _contentBank.Visuals.Count > 0 || _files.Count == 0 ) )
			return _contentBank;

		lock ( _contentBankLock )
		{
			if ( _contentBank is null || ( _contentBank.Visuals.Count == 0 && _files.Count > 0 ) )
				_contentBank = ContentBank.Build( _files.Keys, ReadFile );
		}

		return _contentBank;
	}

	/// <summary>
	/// Loads a curated set of core gameplay animations for a rigged model based on its VisualBank SkeletonResource.
	/// </summary>
	internal List<(string Name, Gr2Animation Clip, bool Looping)> ResolveAnimations( string modelPath )
	{
		var bank = EnsureContentBank();
		string skeletonId = null;

		if ( bank.TryGetVisual( modelPath, out var visual ) )
			skeletonId = visual.SkeletonResource;

		// Some shared base bodies (e.g. HUM_F_NKD_Body_A) are referenced by Cambion/NPC VisualBank entries
		// that stamp a niche skeleton GUID; prefer the standard rig when the model itself isn't that NPC.
		if ( !string.IsNullOrEmpty( skeletonId )
			&& bank.AnimationsBySkeleton.TryGetValue( skeletonId, out var skelAnims )
			&& skelAnims.Count > 0
			&& skelAnims[0].Name.StartsWith( "CAMBION_", StringComparison.OrdinalIgnoreCase )
			&& !modelPath.Contains( "Cambion", StringComparison.OrdinalIgnoreCase ) )
		{
			skeletonId = null;
		}

		// Fallback for models whose VisualBank omits SkeletonResource (e.g. Owlbear, Mind Flayer, Tiefling Strong):
		// match creature folder or humanoid body-type rig prefix against SkeletonBank base skeletons that have animations.
		if ( string.IsNullOrEmpty( skeletonId ) )
			skeletonId = FindFallbackSkeleton( bank, modelPath );

		if ( string.IsNullOrEmpty( skeletonId ) )
			return null;

		var defs = bank.SelectCoreAnimations( skeletonId, maxCount: 20 );
		if ( defs.Count == 0 )
			return null;

		var result = new List<(string Name, Gr2Animation Clip, bool Looping)>( defs.Count );
		foreach ( var def in defs )
		{
			var clip = LoadAnimation( def.SourceFile );
			if ( clip is null )
				continue;

			var looping = def.Name.Contains( "Idle", StringComparison.OrdinalIgnoreCase )
				|| def.Name.Contains( "Walk", StringComparison.OrdinalIgnoreCase )
				|| def.Name.Contains( "Run", StringComparison.OrdinalIgnoreCase )
				|| def.Name.Contains( "Loop", StringComparison.OrdinalIgnoreCase )
				|| def.Name.Contains( "Still", StringComparison.OrdinalIgnoreCase )
				|| def.Name.Contains( "Standing", StringComparison.OrdinalIgnoreCase );

			result.Add( (def.Name, clip, looping) );
		}

		return result;
	}

	static string FindFallbackSkeleton( ContentBank bank, string modelPath )
	{
		var file = Path.GetFileName( modelPath );
		if ( file.Contains( "Head", StringComparison.OrdinalIgnoreCase ) || file.Contains( "Hair", StringComparison.OrdinalIgnoreCase ) )
			return null;

		// 1. Humanoid shared rigs (Tieflings, Elves, Half-Elves, Githyanki, Drow share HUM_* base rigs).
		string rigNeedle = null;
		if ( file.StartsWith( "MFL_", StringComparison.OrdinalIgnoreCase ) ) rigNeedle = "MFL_M_Rig";
		else if ( file.Contains( "_FS_", StringComparison.OrdinalIgnoreCase ) ) rigNeedle = "HUM_FS_Rig";
		else if ( file.Contains( "_MS_", StringComparison.OrdinalIgnoreCase ) ) rigNeedle = "HUM_MS_Rig";
		else if ( file.StartsWith( "HUM_F_", StringComparison.OrdinalIgnoreCase ) || file.StartsWith( "TIF_F_", StringComparison.OrdinalIgnoreCase ) || file.StartsWith( "ELF_F_", StringComparison.OrdinalIgnoreCase ) || file.StartsWith( "HEL_F_", StringComparison.OrdinalIgnoreCase ) || file.StartsWith( "GTY_F_", StringComparison.OrdinalIgnoreCase ) ) rigNeedle = "HUM_F_Rig";
		else if ( file.StartsWith( "HUM_M_", StringComparison.OrdinalIgnoreCase ) || file.StartsWith( "TIF_M_", StringComparison.OrdinalIgnoreCase ) || file.StartsWith( "ELF_M_", StringComparison.OrdinalIgnoreCase ) || file.StartsWith( "HEL_M_", StringComparison.OrdinalIgnoreCase ) || file.StartsWith( "GTY_M_", StringComparison.OrdinalIgnoreCase ) ) rigNeedle = "HUM_M_Rig";

		if ( rigNeedle is not null )
		{
			foreach ( var (skelId, anims) in bank.AnimationsBySkeleton )
			{
				if ( anims.Count > 0 && anims[0].Name.StartsWith( rigNeedle, StringComparison.OrdinalIgnoreCase ) )
					return skelId;
			}
		}

		// 2. Creature folder match (normalize underscores so Mind_Flayer matches Mindflayer).
		if ( modelPath.Contains( "/_Creatures/", StringComparison.OrdinalIgnoreCase ) )
		{
			var idx = modelPath.IndexOf( "/_Creatures/", StringComparison.OrdinalIgnoreCase );
			var rest = modelPath[( idx + "/_Creatures/".Length )..];
			var slash = rest.IndexOf( '/' );
			var creature = ( slash >= 0 ? rest[..slash] : rest ).Replace( "_", "" );
			if ( creature.Length >= 3 )
			{
				var isCub = modelPath.Contains( "Cub", StringComparison.OrdinalIgnoreCase );
				foreach ( var (skelId, skelPath) in bank.Skeletons )
				{
					var normPath = skelPath.Replace( "_", "" );
					if ( normPath.Contains( $"/{creature}/", StringComparison.OrdinalIgnoreCase )
						&& !skelPath.Contains( "Head", StringComparison.OrdinalIgnoreCase )
						&& skelPath.Contains( "Cub", StringComparison.OrdinalIgnoreCase ) == isCub
						&& bank.AnimationsBySkeleton.ContainsKey( skelId ) )
					{
						return skelId;
					}
				}
			}
		}

		return null;
	}

	Gr2Animation LoadAnimation( string path )
	{
		if ( string.IsNullOrEmpty( path ) )
			return null;

		if ( _animations.TryGetValue( path, out var cached ) )
			return cached;

		Gr2Animation anim = null;
		try
		{
			var data = ReadFile( path );
			if ( data is not null )
				anim = Gr2Animation.Open( data );
		}
		catch ( Exception ex ) when ( ex is InvalidDataException or NotSupportedException or IOException or ArgumentOutOfRangeException )
		{
			Log.Warning( $"[bg3] Anim {path}: {ex.Message}" );
		}

		_animations[path] = anim;
		return anim;
	}

	/// <summary>
	/// Resolves the s&amp;box material for one mesh of a GR2 model using BG3's VisualBank/MaterialBank,
	/// falling back to filename-based texture matching when no bank entry exists.
	/// </summary>
	internal Material ResolveMaterial( string modelPath, string meshName, int bindingIndex, IReadOnlyDictionary<string, Vector3> vectorOverrides = null, IReadOnlyDictionary<string, float> scalarOverrides = null )
	{
		var bank = EnsureContentBank();

		if ( bank.TryGetVisual( modelPath, out var visual ) )
		{
			var materialId = visual.ResolveMaterialId( meshName, bindingIndex );
			if ( !string.IsNullOrEmpty( materialId ) )
			{
				var hasOverrides = vectorOverrides is { Count: > 0 } || scalarOverrides is { Count: > 0 };
				if ( !hasOverrides && _materials.TryGetValue( materialId, out var cached ) )
					return cached;

				if ( bank.Materials.TryGetValue( materialId, out var matDef ) )
				{
					if ( hasOverrides )
						matDef = CloneWithOverrides( matDef, vectorOverrides, scalarOverrides );

					var built = BuildMaterialFromDef( bank, matDef, modelPath, meshName );
					if ( !hasOverrides )
						_materials[materialId] = built;
					return built;
				}
			}
		}

		return BuildFallbackMaterial( modelPath, meshName );
	}

	static ContentBank.MaterialDef CloneWithOverrides( ContentBank.MaterialDef src, IReadOnlyDictionary<string, Vector3> vectorOverrides, IReadOnlyDictionary<string, float> scalarOverrides )
	{
		var copy = new ContentBank.MaterialDef
		{
			Id = src.Id,
			Name = src.Name,
			ShaderFile = src.ShaderFile
		};
		foreach ( var (k, v) in src.Texture2Ds ) copy.Texture2Ds[k] = v;
		foreach ( var (k, v) in src.VirtualTextures ) copy.VirtualTextures[k] = v;
		foreach ( var (k, v) in src.Scalars ) copy.Scalars[k] = v;
		foreach ( var (k, v) in src.Vectors ) copy.Vectors[k] = v;
		if ( vectorOverrides is not null )
			foreach ( var (k, v) in vectorOverrides ) copy.Vectors[k] = v;
		if ( scalarOverrides is not null )
			foreach ( var (k, v) in scalarOverrides ) copy.Scalars[k] = v;
		return copy;
	}

	Material BuildMaterialFromDef( ContentBank bank, ContentBank.MaterialDef def, string modelPath, string meshName )
	{
		var matName = string.IsNullOrEmpty( def.Name ) ? def.Id : def.Name;

		// Helper for explicit 2D DDS maps declared by the material (optionally inheriting defaults from its .lsf shader template).
		Dictionary<string, string> templateTex = null;
		string FindTex2D( bool allowTemplate, params string[] paramNames )
		{
			foreach ( var p in paramNames )
			{
				if ( def.Texture2Ds.TryGetValue( p, out var texId ) && bank.Textures.TryGetValue( texId, out var path ) && !IsLowTexture( path ) )
					return path;
			}

			if ( allowTemplate && !string.IsNullOrEmpty( def.ShaderFile ) )
			{
				templateTex ??= GetTemplateTextures( bank, def.ShaderFile );
				foreach ( var p in paramNames )
				{
					if ( templateTex.TryGetValue( p, out var path ) && !IsLowTexture( path ) )
						return path;
				}
			}

			return null;
		}

		// Route BG3 procedural/parallax eye materials to the dedicated eye shader.
		if ( IsEyeMaterial( def ) )
		{
			var regionPath = FindTex2D( true, "RegionMask" );
			var partsPath = FindTex2D( true, "ColorsMask" );
			if ( regionPath is not null || partsPath is not null )
				return BuildEyeMaterial( def, matName, regionPath, partsPath, FindTex2D( true, "IrisNormal", "normalmap", "NormalMap" ) );
		}

		// Route BG3 CHAR_Hair / beard materials to the dedicated hair shader (ID/Depth/Root/Alpha MSKA + Tint dyeing).
		if ( def.ShaderFile is not null && def.ShaderFile.Contains( "CHAR_Hair", StringComparison.OrdinalIgnoreCase ) )
		{
			var mskaPath = FindTex2D( true, "ID_Depth_Root_Alpha_MSKA", "IDMsk" );
			var hairNormalPath = FindTex2D( true, "normalmap", "NormalMap", "NM_Map" );
			return BuildHairMaterial( def, matName, mskaPath, hairNormalPath );
		}

		Texture color = null, normal = null, physical = null, emissive = null;
		var normalInAlpha = false;

		// 1. Virtual Texture (Granite GTS/GTP) — primary source for most BG3 assets.
		string gtexHash = null;
		foreach ( var vtId in def.VirtualTextures.Values )
		{
			if ( bank.VirtualTextures.TryGetValue( vtId, out gtexHash ) )
				break;
		}

		if ( gtexHash is not null )
		{
			color = LoadGtexTexture( gtexHash, 0 );
			normal = LoadGtexTexture( gtexHash, 1 );
			physical = LoadGtexTexture( gtexHash, 2 );
			normalInAlpha = normal is not null;
		}

		// 2. Explicit 2D DDS maps declared by the material.
		var colorUsesUv1 = false;
		Texture bodyColorTex = null;
		if ( color is null )
		{
			var colorPath = FindTex2D( false, "basecolor", "BaseColorMap", "basemap", "Albedo", "AlbedoMap", "Diffuse", "DiffuseMap", "ColorMap", "MainTexture", "Texture", "_Layer_1_Map", "Texture_01_Map", "BaseColor_NonSkin", "BaseColor_Map" );
			if ( colorPath is null )
			{
				colorPath = FindTex2D( false, "Body_color_texture" );
				if ( colorPath is not null )
					colorUsesUv1 = true;
			}
			else if ( FindTex2D( false, "Body_color_texture" ) is { } bodyColPath )
			{
				// CHAR_Feathers uses basecolor on UV0 (feather detail + alpha) multiplied by Body_color_texture on UV1.
				bodyColorTex = LoadTexture( bodyColPath );
			}
			if ( colorPath is not null )
				color = LoadTexture( colorPath );
		}

		if ( normal is null )
		{
			var normalPath = FindTex2D( true, "normalmap", "NormalMap", "NM_Map", "Normal", "Fur_normalmap", "IrisNormal", "NM" );
			if ( normalPath is not null )
			{
				normal = LoadTexture( normalPath );
				normalInAlpha = TextureHasAlpha( normalPath );
			}
		}

		// Route BG3 HMVY/CLEA character skin materials:
		// - 2D head materials (CHAR_Skin_Head_*) bind explicit HMVY + CLEA Texture2Ds.
		// - VT body materials (CHAR_Skin_Body) pack CLEA in VT layer 0, Normal in layer 1, and HMVY in layer 2.
		var isSkinShader = def.ShaderFile is not null && def.ShaderFile.Contains( "CHAR_Skin", StringComparison.OrdinalIgnoreCase );
		if ( isSkinShader )
		{
			var hmvyPath = FindTex2D( false, "HMVY" );
			var hmvyTex = hmvyPath is not null ? LoadTexture( hmvyPath ) : physical;
			if ( hmvyTex is not null )
			{
				var cleaPath = FindTex2D( false, "CLEA", "Clea" );
				var cleaTex = cleaPath is not null ? LoadTexture( cleaPath ) : color;
				var detailPath = FindTex2D( true, "DetailNormalMap" );
				var detailTex = detailPath is not null ? LoadTexture( detailPath ) : null;
				return BuildSkinMaterial( def, matName, hmvyTex, cleaTex, normal, normalInAlpha, detailTex, detailPath is not null && TextureHasAlpha( detailPath ) );
			}
		}
		else if ( color is null && FindTex2D( false, "HMVY" ) is { } hmvyPath && LoadTexture( hmvyPath ) is { } hmvyTex )
		{
			var cleaPath = FindTex2D( false, "CLEA", "Clea" );
			var detailPath = FindTex2D( true, "DetailNormalMap" );
			var detailTex = detailPath is not null ? LoadTexture( detailPath ) : null;
			return BuildSkinMaterial( def, matName, hmvyTex, cleaPath is not null ? LoadTexture( cleaPath ) : null, normal, normalInAlpha, detailTex, detailPath is not null && TextureHasAlpha( detailPath ) );
		}

		// Determine whether this material is a double-sided alpha-cutout surface (fur, feathers, hair, foliage, lashes).
		var alphaMaskPath = FindTex2D( true, "ID_Depth_Root_Alpha_MSKA", "IDMsk", "MaskTexture", "_Mask_Map" );
		var maskTex = alphaMaskPath is not null ? LoadTexture( alphaMaskPath ) : null;
		var isCutout = maskTex is not null || colorUsesUv1 || bodyColorTex is not null || IsAlphaTested( def.ShaderFile, def.Name, meshName );

		var shaderPath = isCutout ? "shaders/bg3_cutout.shader" : "shaders/bg3.shader";
		var material = Material.Create( $"bg3/{matName}.vmat", shaderPath );

		if ( physical is null )
		{
			var physicalPath = FindTex2D( false, "physicalmap", "PhysicalMap", "Fur_physicalmap", "Physical", "PM" );
			if ( physicalPath is not null )
				physical = LoadTexture( physicalPath );
		}

		var emissivePath = FindTex2D( false, "Glowmap", "GlowMap", "Emissive", "EmissiveMap", "GM" );
		if ( emissivePath is not null )
			emissive = LoadTexture( emissivePath );

		// Fallback to filename-based DDS lookup if a VT hash had no page file and no 2D albedo was found.
		if ( color is null && def.VirtualTextures.Count > 0 )
		{
			var fallbackColor = FindTexture( modelPath, "_BM", "_BMA", "_C", "_D" );
			if ( fallbackColor is not null )
				color = LoadTexture( fallbackColor );
		}

		ApplyMaterialMaps( material, color, normal, normalInAlpha, physical, emissive );
		if ( isCutout )
		{
			if ( colorUsesUv1 )
				material.Set( "g_bColorUsesUv1", true );
			if ( bodyColorTex is not null )
			{
				material.Set( "g_tBodyColor", bodyColorTex );
				material.Set( "g_bHasBodyColor", true );
			}
			if ( maskTex is not null )
			{
				material.Set( "g_tMask", maskTex );
				material.Set( "g_bHasAlphaMask", true );
			}
		}

		// 3. BG3 dye mask (independent of alpha mask so fur/feather cards get BOTH cutout alpha AND coat markings):
		// armor uses MSKColor (Cloth/Leather/Metal_Primary); creatures use MSKcloth (Color_01/02/03).
		var hasDyeMask = false;
		if ( color is not null && FindTex2D( false, "MSKColor", "MSKcloth" ) is { } dyePath && LoadTexture( dyePath ) is { } dyeTex )
		{
			var hasDyeR = TryGetVector( def, out var dyeR, "Cloth_Primary", "Color_01", "Feather_Color_01", "Leather_Primary" );
			var hasDyeG = TryGetVector( def, out var dyeG, "Leather_Primary", "Color_02", "Feather_Color_02", "Leather_Secondary", "Cloth_Secondary" );
			var hasDyeB = TryGetVector( def, out var dyeB, "Metal_Primary", "Color_03", "Feather_Color_03", "Leather_Tertiary", "Cloth_Tertiary" );
			if ( hasDyeR || hasDyeG || hasDyeB )
			{
				material.Set( "g_tDyeMask", dyeTex );
				material.Set( "g_bHasDyeMask", true );
				material.Set( "g_vDyeR", hasDyeR ? dyeR : Vector3.One );
				material.Set( "g_vDyeG", hasDyeG ? dyeG : Vector3.One );
				material.Set( "g_vDyeB", hasDyeB ? dyeB : Vector3.One );
				hasDyeMask = true;
			}
		}

		// Apply authored tint only when no dye mask is already coloring the surface.
		if ( !hasDyeMask )
		{
			var tint = ResolveVectorTint( def, hasColor: color is not null );
			if ( tint.HasValue )
			{
				material.Set( "g_vTint", tint.Value );
				material.Set( "g_bHasTint", true );
			}
		}

		// 4. Scalar parameters (roughness / metalness / glow).
		if ( def.ShaderFile is not null && def.ShaderFile.Contains( "Eye", StringComparison.OrdinalIgnoreCase ) )
			material.Set( "g_flRoughness", 0.08f );
		else if ( def.Scalars.TryGetValue( "Roughness", out var roughness ) && roughness > 0 )
			material.Set( "g_flRoughness", roughness );

		if ( def.Scalars.TryGetValue( "Metalness", out var metalness ) )
			material.Set( "g_flMetalness", metalness );

		if ( emissive is not null && def.Scalars.TryGetValue( "GlowMultiplier", out var glow ) && glow > 0 )
			material.Set( "g_flGlowStrength", glow );

		return material;
	}

	static bool IsEyeMaterial( ContentBank.MaterialDef def )
	{
		if ( def.Texture2Ds.ContainsKey( "RegionMask" ) || def.Texture2Ds.ContainsKey( "ColorsMask" ) )
			return true;

		var s = def.ShaderFile;
		return !string.IsNullOrEmpty( s )
			&& s.Contains( "Eye", StringComparison.OrdinalIgnoreCase )
			&& !s.Contains( "Lash", StringComparison.OrdinalIgnoreCase )
			&& !s.Contains( "Shadow", StringComparison.OrdinalIgnoreCase )
			&& !s.Contains( "Brow", StringComparison.OrdinalIgnoreCase );
	}

	Material BuildEyeMaterial( ContentBank.MaterialDef def, string matName, string regionPath, string partsPath, string normalPath )
	{
		var material = Material.Create( $"bg3/{matName}.vmat", "shaders/bg3_eye.shader" );

		if ( regionPath is not null && LoadTexture( regionPath ) is { } regionTex )
		{
			material.Set( "g_tRegionMask", regionTex );
			material.Set( "g_bHasRegionMask", true );
		}

		if ( partsPath is not null && LoadTexture( partsPath ) is { } partsTex )
		{
			material.Set( "g_tColorsMask", partsTex );
			material.Set( "g_bHasColorsMask", true );
		}

		if ( normalPath is not null && LoadTexture( normalPath ) is { } normalTex )
		{
			material.Set( "g_tIrisNormal", normalTex );
			material.Set( "g_bHasNormal", true );
			material.Set( "g_bNormalInAlpha", TextureHasAlpha( normalPath ) );
		}

		var hasIris = TryGetVector( def, out var irisColor, "Eyes_IrisColour", "IrisColor" ) && irisColor.LengthSquared > 0.0001f;
		var hasIris2 = TryGetVector( def, out var iris2Color, "Eyes_IrisSecondaryColour", "IrisSecondaryColor" ) && iris2Color.LengthSquared > 0.0001f;
		if ( !hasIris )
			irisColor = hasIris2 ? iris2Color : new Vector3( 0.35f, 0.25f, 0.15f );
		if ( !hasIris2 )
			iris2Color = irisColor * 0.7f;

		var scleraColor = TryGetVector( def, out var sc, "Eyes_ScleraColour", "ScleraColor" ) && sc.LengthSquared > 0.0001f
			? sc
			: new Vector3( 0.55f, 0.48f, 0.44f );

		var bloodColor = TryGetVector( def, out var bc, "Eyes_BloodColour", "BloodColor" ) && bc.LengthSquared > 0.0001f
			? bc
			: new Vector3( 0.35f, 0.04f, 0.03f );

		material.Set( "g_vIrisColor", irisColor );
		material.Set( "g_vIrisSecondaryColor", iris2Color );
		material.Set( "g_vScleraColor", scleraColor );
		material.Set( "g_vBloodColor", bloodColor );

		if ( TryGetVector( def, out var glowColor, "Eyes_GlowColour" ) && glowColor.LengthSquared > 0.0001f )
		{
			var glowStrength = def.Scalars.TryGetValue( "GlowStrength", out var gs ) && gs > 0 ? gs
				: def.Scalars.TryGetValue( "GlowMultiplier", out var gm ) && gm > 0 ? gm
				: 0.45f;
			material.Set( "g_vGlowColor", glowColor );
			material.Set( "g_flGlowStrength", glowStrength );
		}
		else
		{
			material.Set( "g_vGlowColor", Vector3.Zero );
			material.Set( "g_flGlowStrength", 0f );
		}

		return material;
	}

	Material BuildHairMaterial( ContentBank.MaterialDef def, string matName, string mskaPath, string normalPath )
	{
		var material = Material.Create( $"bg3/{matName}.vmat", "shaders/bg3_hair.shader" );

		if ( mskaPath is not null && LoadTexture( mskaPath ) is { } mskaTex )
		{
			material.Set( "Mska", mskaTex );
			material.Set( "HasMska", true );
		}

		if ( normalPath is not null && LoadTexture( normalPath ) is { } normalTex )
		{
			material.Set( "Normal", normalTex );
			material.Set( "HasNormal", true );
			material.Set( "NormalInAlpha", TextureHasAlpha( normalPath ) );
		}

		var hairColor = TryGetVector( def, out var hc, "Hair_Color", "Beard_Color", "Hair_Scalp_Color", "HairColor" ) && hc.LengthSquared > 0.0001f
			? hc
			: new Vector3( 0.18f, 0.12f, 0.08f );
		material.Set( "HairColor", hairColor );

		if ( TryGetVector( def, out var hi, "Highlight_Color", "Beard_Highlight_Color" ) && hi.LengthSquared > 0.0001f )
			material.Set( "HighlightColor", hi );

		if ( TryGetVector( def, out var gr, "Hair_Graying_Color", "Beard_Graying_Color", "Hair_Scalp_Graying_Color" ) && gr.LengthSquared > 0.0001f )
			material.Set( "GrayingColor", gr );

		if ( def.Scalars.TryGetValue( "Highlight_Intensity", out var hiInt ) )
			material.Set( "HighlightIntensity", hiInt );
		if ( def.Scalars.TryGetValue( "Graying_Intensity", out var grInt ) || def.Scalars.TryGetValue( "Beard_Graying_Intensity", out grInt ) )
			material.Set( "GrayingIntensity", grInt );
		if ( def.Scalars.TryGetValue( "IDContrast", out var idc ) && idc > 0 )
			material.Set( "IdContrast", idc );
		if ( def.Scalars.TryGetValue( "ColorDepthContrast", out var cdc ) && cdc > 0 )
			material.Set( "DepthContrast", cdc );
		if ( def.Scalars.TryGetValue( "Roughness", out var r ) && r > 0 )
			material.Set( "HairRoughness", r );

		return material;
	}

	Material BuildSkinMaterial( ContentBank.MaterialDef def, string matName, Texture hmvyTex, Texture cleaTex, Texture normalTex, bool normalInAlpha, Texture detailNormalTex, bool detailNormalInAlpha )
	{
		var material = Material.Create( $"bg3/{matName}.vmat", "shaders/bg3_skin.shader" );

		_skinDiffuseWarp ??= Texture.Load( "materials/default/default_skin_diffusewarp.tga" );
		if ( _skinDiffuseWarp is not null )
			material.Set( "DiffuseFalloff", _skinDiffuseWarp );

		material.Set( "Hmvy", hmvyTex );
		material.Set( "HasHmvy", true );

		if ( cleaTex is not null )
		{
			material.Set( "Clea", cleaTex );
			material.Set( "HasClea", true );
		}

		if ( normalTex is not null )
		{
			material.Set( "Normal", normalTex );
			material.Set( "HasNormal", true );
			material.Set( "NormalInAlpha", normalInAlpha );
		}

		if ( detailNormalTex is not null )
		{
			material.Set( "DetailNormal", detailNormalTex );
			material.Set( "HasDetailNormal", true );
			material.Set( "DetailNormalInAlpha", detailNormalInAlpha );
			var tiling = def.Scalars.TryGetValue( "DetailNormalTiling", out var t ) && t > 0.1f ? t : 15f;
			material.Set( "DetailNormalTiling", tiling );
		}

		material.Set( "MelaninColor", def.Vectors.TryGetValue( "MelaninColor", out var melanin ) ? melanin : new Vector3( 0.05f, 0.02f, 0.01f ) );
		material.Set( "HemoglobinColor", def.Vectors.TryGetValue( "HemoglobinColor", out var hemo ) ? hemo : new Vector3( 0.65f, 0.01f, 0.01f ) );
		material.Set( "VeinColor", def.Vectors.TryGetValue( "VeinColor", out var vein ) ? vein : new Vector3( 0.00f, 0.27f, 0.59f ) );
		material.Set( "YellowingColor", def.Vectors.TryGetValue( "YellowingColor", out var yellow ) ? yellow : new Vector3( 1.00f, 0.80f, 0.19f ) );
		material.Set( "EyebrowColor", def.Vectors.TryGetValue( "Eyebrow_Color", out var brow ) ? brow : new Vector3( 0.05f, 0.03f, 0.02f ) );
		material.Set( "LipsColor", def.Vectors.TryGetValue( "Lips_Makeup_Color", out var lips ) ? lips : new Vector3( 0.55f, 0.18f, 0.16f ) );

		material.Set( "MelaninAmount", def.Scalars.TryGetValue( "MelaninAmount", out var melAmt ) ? melAmt : 0.30f );
		material.Set( "MelaninRemovalAmount", def.Scalars.TryGetValue( "MelaninRemovalAmount", out var melRem ) ? melRem : 0.0f );
		material.Set( "MelaninDarkThreshold", def.Scalars.TryGetValue( "MelaninDarkThreshold", out var melThr ) ? melThr : 0.90f );
		material.Set( "MelaninDarkMultiplier", def.Scalars.TryGetValue( "MelaninDarkMultiplier", out var melMul ) ? melMul : 2.0f );
		material.Set( "HemoglobinAmount", def.Scalars.TryGetValue( "HemoglobinAmount", out var hemoAmt ) ? hemoAmt : 0.75f );
		material.Set( "VeinAmount", def.Scalars.TryGetValue( "VeinAmount", out var veinAmt ) ? veinAmt : 0.50f );
		material.Set( "YellowingAmount", def.Scalars.TryGetValue( "YellowingAmount", out var yelAmt ) ? yelAmt : 0.25f );

		return material;
	}

	/// <summary>
	/// Extracts default texture parameter bindings (e.g. <c>IDMsk</c>, <c>Fur_normalmap</c>) from a
	/// parent BG3 material template <c>.lsf</c> file so material instances inherit them automatically.
	/// </summary>
	Dictionary<string, string> GetTemplateTextures( ContentBank bank, string shaderFile )
	{
		_templateTextures ??= new( StringComparer.OrdinalIgnoreCase );
		if ( _templateTextures.TryGetValue( shaderFile, out var cached ) )
			return cached;

		var result = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		_templateTextures[shaderFile] = result;

		var data = ReadFile( shaderFile );
		if ( data is null || data.Length < 64 )
			return result;

		try
		{
			var lsf = LsfFile.Open( data );
			string lastParam = null;
			var lastParamIndex = -100;

			for ( var i = 0; i < lsf.AttributeCount; i++ )
			{
				var name = lsf.AttributeName( i );
				if ( name == "ParameterName" )
				{
					var val = lsf.ReadString( i );
					if ( !string.IsNullOrEmpty( val ) )
					{
						lastParam = val;
						lastParamIndex = i;
					}
				}
				else if ( name == "ID" && lastParam is not null && i - lastParamIndex <= 12 )
				{
					var val = lsf.ReadString( i );
					if ( !string.IsNullOrEmpty( val ) && bank.Textures.TryGetValue( val, out var texPath ) )
					{
						result.TryAdd( lastParam, texPath );
						lastParam = null;
					}
				}
			}
		}
		catch ( Exception ex ) when ( ex is InvalidDataException or NotSupportedException or IOException or ArgumentOutOfRangeException )
		{
			// Ignore malformed templates.
		}

		return result;
	}

	Material BuildFallbackMaterial( string modelPath, string meshName )
	{
		var colorPath = FindTexture( modelPath, "_BM", "_BMA", "_C", "_D", "" );
		var normalPath = FindTexture( modelPath, "_NM" );
		var physicalPath = FindTexture( modelPath, "_PM" );
		var emissivePath = FindTexture( modelPath, "_GM" );

		var isCutout = IsAlphaTested( null, null, meshName );
		var material = Material.Create( $"{modelPath}.vmat", isCutout ? "shaders/bg3_cutout.shader" : "shaders/bg3.shader" );
		var color = LoadTexture( colorPath );
		var normal = LoadTexture( normalPath );
		var physical = LoadTexture( physicalPath );
		var emissive = LoadTexture( emissivePath );
		var normalInAlpha = normal is not null && TextureHasAlpha( normalPath );

		ApplyMaterialMaps( material, color, normal, normalInAlpha, physical, emissive );

		return material;
	}

	static void ApplyMaterialMaps( Material material, Texture color, Texture normal, bool normalInAlpha, Texture physical, Texture emissive )
	{
		material.Set( "g_vTint", Vector3.One );
		material.Set( "g_bHasTint", false );
		material.Set( "g_flNormalScale", 1f );
		material.Set( "g_flRoughness", 0.72f );
		material.Set( "g_flMetalness", 0f );

		if ( color is not null )
		{
			material.Set( "g_tColor", color );
			material.Set( "g_bHasColor", true );
		}

		if ( normal is not null )
		{
			material.Set( "g_tNormal", normal );
			material.Set( "g_bHasNormal", true );
			material.Set( "g_bNormalInAlpha", normalInAlpha );
		}

		if ( physical is not null )
		{
			material.Set( "g_tPhysical", physical );
			material.Set( "g_bHasPhysical", true );
		}

		if ( emissive is not null )
		{
			material.Set( "g_tEmissive", emissive );
			material.Set( "g_bHasEmissive", true );
			material.Set( "g_flGlowStrength", 1f );
		}
	}

	static bool TryGetVector( ContentBank.MaterialDef def, out Vector3 value, params string[] keys )
	{
		foreach ( var key in keys )
		{
			if ( def.Vectors.TryGetValue( key, out value ) )
				return true;
		}
		value = default;
		return false;
	}

	static Vector3? ResolveVectorTint( ContentBank.MaterialDef def, bool hasColor )
	{
		if ( hasColor )
		{
			// Feather/fur cards with grayscale or masked textures can use Feather_Color_01 / Color_01 when no VT is present.
			if ( def.VirtualTextures.Count == 0 )
			{
				foreach ( var key in new[] { "Feather_Color_01", "Color_01" } )
				{
					if ( def.Vectors.TryGetValue( key, out var v ) && ( v.x > 0.001f || v.y > 0.001f || v.z > 0.001f ) )
						return v;
				}
			}

			return null;
		}

		foreach ( var key in new[] { "BaseColor", "Color", "TintColor", "DiffuseColor", "Feather_Color_01", "Color_01", "Hair_Scalp_Color", "HairColor", "Hair_Color", "Beard_Scalp_Color", "Eyebrow_Color", "Eyes_IrisColour", "Eyes_ScleraColour", "IrisColor", "EyeColor", "NonSkinColor" } )
		{
			if ( def.Vectors.TryGetValue( key, out var v ) && ( v.x > 0.001f || v.y > 0.001f || v.z > 0.001f ) )
				return v;
		}

		// Eyelashes/lash shadow cards have no basecolor texture; tint dark so they don't render bright white.
		if ( def.ShaderFile is not null && def.ShaderFile.Contains( "Lash", StringComparison.OrdinalIgnoreCase ) )
			return new Vector3( 0.03f, 0.025f, 0.02f );

		// Hair/scalp presets with no explicit vector override default to dark brown instead of flat white.
		if ( def.ShaderFile is not null && ( def.ShaderFile.Contains( "Hair", StringComparison.OrdinalIgnoreCase ) || def.ShaderFile.Contains( "Scalp", StringComparison.OrdinalIgnoreCase ) ) )
			return new Vector3( 0.22f, 0.14f, 0.09f );

		// Human/NPC skin shaders synthesize albedo from HMVY + Melanin/Hemoglobin; use a natural warm skin tone as fallback.
		if ( def.ShaderFile is not null && def.ShaderFile.Contains( "Skin", StringComparison.OrdinalIgnoreCase ) )
			return new Vector3( 0.78f, 0.58f, 0.47f );

		return null;
	}

	static bool IsAlphaTested( string shaderFile, string matName, string meshName )
	{
		static bool Matches( string s ) =>
			!string.IsNullOrEmpty( s ) && (
				s.Contains( "AlphaTest", StringComparison.OrdinalIgnoreCase ) ||
				s.Contains( "Fur", StringComparison.OrdinalIgnoreCase ) ||
				s.Contains( "Feather", StringComparison.OrdinalIgnoreCase ) ||
				s.Contains( "Hair", StringComparison.OrdinalIgnoreCase ) ||
				s.Contains( "Beard", StringComparison.OrdinalIgnoreCase ) ||
				s.Contains( "Eyelash", StringComparison.OrdinalIgnoreCase ) ||
				s.Contains( "Eyebrow", StringComparison.OrdinalIgnoreCase ) ||
				s.Contains( "Foliage", StringComparison.OrdinalIgnoreCase ) ||
				s.Contains( "Leaves", StringComparison.OrdinalIgnoreCase ) );

		return Matches( shaderFile ) || Matches( matName ) || Matches( meshName );
	}

	/// <summary>Indexes the Granite tile set headers and page files by file name.</summary>
	void IndexGraniteFiles()
	{
		foreach ( var path in _files.Keys )
		{
			if ( path.EndsWith( ".gts", StringComparison.OrdinalIgnoreCase ) || path.EndsWith( ".gtp", StringComparison.OrdinalIgnoreCase ) )
				_pageFilesByName[Path.GetFileName( path )] = path;
		}
	}

	/// <summary>
	/// Composes one layer of a GTex from its Granite tile set and decodes the resulting DDS.
	/// </summary>
	internal Texture LoadGtexTexture( string gtexHash, int layer )
	{
		var key = $"{gtexHash}:{layer}";
		if ( _gtexTextures.TryGetValue( key, out var cached ) )
			return cached;

		Texture texture = null;

		try
		{
			var pageName = _pageFilesByName.Keys.FirstOrDefault( name => name.EndsWith( $"_{gtexHash}.gtp", StringComparison.OrdinalIgnoreCase ) );
			if ( pageName is not null )
			{
				var setName = pageName[..^4] + "s";
				setName = setName[..setName.LastIndexOf( '_' )] + ".gts";

				if ( !_tileSets.TryGetValue( setName, out var tileSet ) )
				{
					var setPath = _pageFilesByName.GetValueOrDefault( setName );
					var setData = setPath is null ? null : ReadFile( setPath );
					if ( setData is not null )
						_tileSets[setName] = tileSet = GraniteTileSet.Open( setData );
				}

				if ( tileSet is not null )
				{
					GranitePageFile OpenPage( int index )
					{
						var name = tileSet.PageFiles[index].Name;
						var path = _pageFilesByName.GetValueOrDefault( name );
						var data = path is null ? null : ReadFile( path );
						return data is null ? null : GranitePageFile.Open( name, data, (int)tileSet.PageSize );
					}

					var dds = GraniteTexture.BuildDds( tileSet, gtexHash, layer, OpenPage );
					if ( dds is not null )
						texture = TextureLoader.FromDds( dds );
				}
			}
		}
		catch ( Exception ex ) when ( ex is InvalidDataException or NotSupportedException or IOException or ArgumentOutOfRangeException )
		{
			Log.Warning( $"[bg3] GTex {gtexHash} layer {layer}: {ex.Message}" );
		}

		_gtexTextures[key] = texture;
		return texture;
	}

	/// <summary>Low-res copies live in a solid package, which cannot be read entry by entry.</summary>
	static bool IsLowTexture( string path ) => path.Contains( "_lowtex", StringComparison.OrdinalIgnoreCase );

	Dictionary<string, string> BuildTextureIndex()
	{
		var index = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		var prefixes = new Dictionary<string, List<string>>( StringComparer.OrdinalIgnoreCase );

		foreach ( var path in _files.Keys )
		{
			if ( !path.EndsWith( ".DDS", StringComparison.OrdinalIgnoreCase ) )
				continue;

			var file = Path.GetFileName( path );
			index[file] = path;

			var key = file[..Math.Min( 12, file.Length )];
			if ( !prefixes.TryGetValue( key, out var list ) )
				prefixes[key] = list = [];

			list.Add( path );
		}

		_textureByPrefix = prefixes.ToDictionary( pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.OrdinalIgnoreCase );

		return index;
	}

	/// <summary>Decodes a DDS from the packages, cached by path.</summary>
	internal Texture LoadTexture( string path )
	{
		if ( path is null )
			return null;

		if ( _textures.TryGetValue( path, out var cached ) )
			return cached;

		Texture texture = null;

		try
		{
			var data = ReadFile( path );
			if ( data is not null )
				texture = TextureLoader.FromDds( data );
		}
		catch ( NotSupportedException )
		{
			// Solid packages hold low-resolution fallbacks; their higher-res counterpart wins.
		}

		_textures[path] = texture;

		return texture;
	}

	/// <summary>Whether a DDS carries an alpha channel (BG3 packs the normal X there).</summary>
	internal bool TextureHasAlpha( string path )
	{
		if ( path is null )
			return false;

		if ( _textureAlpha.TryGetValue( path, out var cached ) )
			return cached;

		var data = ReadFile( path );
		var hasAlpha = false;

		if ( data is not null && data.Length >= 128 )
		{
			var fourCC = System.Text.Encoding.ASCII.GetString( data, 84, 4 );
			hasAlpha = fourCC is "DXT3" or "DXT4" or "DXT5" or "DX10";
		}

		_textureAlpha[path] = hasAlpha;
		return hasAlpha;
	}

	/// <summary>Every file path the mounted packages provide.</summary>
	public IEnumerable<string> FilePaths => _files.Keys;
}
