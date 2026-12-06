using System;
using System.Collections.Generic;

namespace BaldursGate3.Formats;

/// <summary>
/// Indexes Baldur's Gate 3's <c>Content/.../_merged.lsf</c> resource banks:
/// <c>VisualBank</c> (GR2 mesh -> MaterialID), <c>MaterialBank</c> (MaterialID -> texture/VT/parameter bindings),
/// <c>TextureBank</c> (TextureID -> DDS path), and <c>VirtualTextureBank</c> (VTID -> GTex hash).
/// </summary>
internal sealed class ContentBank
{
	public sealed class MaterialDef
	{
		public string Id { get; init; }
		public string Name { get; set; }
		public string ShaderFile { get; set; }
		public Dictionary<string, string> Texture2Ds { get; } = new( StringComparer.OrdinalIgnoreCase );
		public Dictionary<string, string> VirtualTextures { get; } = new( StringComparer.OrdinalIgnoreCase );
		public Dictionary<string, Vector3> Vectors { get; } = new( StringComparer.OrdinalIgnoreCase );
		public Dictionary<string, float> Scalars { get; } = new( StringComparer.OrdinalIgnoreCase );
	}

	public sealed class VisualDef
	{
		public string SourceFile { get; init; }
		public string SkeletonResource { get; set; }
		/// <summary>Maps GR2 mesh name (e.g. "OWLBEAR_A_Body_Mesh") to MaterialBank GUID.</summary>
		public Dictionary<string, string> MeshMaterials { get; } = new( StringComparer.OrdinalIgnoreCase );
		/// <summary>Maps trailing ObjectID index (0, 1, 2...) to MaterialBank GUID.</summary>
		public Dictionary<int, string> IndexMaterials { get; } = new();
		public string FirstMaterialId { get; set; }

		public string ResolveMaterialId( string meshName, int bindingIndex )
		{
			if ( !string.IsNullOrEmpty( meshName ) && MeshMaterials.TryGetValue( meshName, out var byName ) )
				return byName;

			if ( IndexMaterials.TryGetValue( bindingIndex, out var byIndex ) )
				return byIndex;

			return FirstMaterialId;
		}
	}

	public readonly record struct AnimationDef( string Name, string SourceFile, string SkeletonResource );

	public readonly record struct CharacterSlot( string Slot, string VisualResource );

	public sealed class CharacterVisualDef
	{
		public string Id { get; init; }
		public string Name { get; set; }
		public string BaseVisual { get; set; }
		public string BodySetVisual { get; set; }
		public List<CharacterSlot> Slots { get; } = [];
		public Dictionary<string, Vector3> Vectors { get; } = new( StringComparer.OrdinalIgnoreCase );
		public Dictionary<string, float> Scalars { get; } = new( StringComparer.OrdinalIgnoreCase );
		public List<string> PresetIds { get; } = [];
	}

	public sealed class MaterialPresetDef
	{
		public string Id { get; init; }
		public string Name { get; set; }
		public Dictionary<string, Vector3> Vectors { get; } = new( StringComparer.OrdinalIgnoreCase );
		public Dictionary<string, float> Scalars { get; } = new( StringComparer.OrdinalIgnoreCase );
	}

	public Dictionary<string, string> Textures { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, string> VirtualTextures { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, MaterialDef> Materials { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, VisualDef> Visuals { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, VisualDef> VisualsByFileName { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, string> VisualsById { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, string> Skeletons { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, List<AnimationDef>> AnimationsBySkeleton { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, CharacterVisualDef> CharacterVisuals { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, CharacterVisualDef> CharacterVisualsByName { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, MaterialPresetDef> MaterialPresets { get; } = new( StringComparer.OrdinalIgnoreCase );

	public bool TryGetVisual( string modelPath, out VisualDef visual )
	{
		if ( Visuals.TryGetValue( modelPath, out visual ) )
			return true;

		var fileName = System.IO.Path.GetFileName( modelPath );
		return !string.IsNullOrEmpty( fileName ) && VisualsByFileName.TryGetValue( fileName, out visual );
	}

	enum BankKind : byte
	{
		None = 0,
		Texture = 1,
		VirtualTexture = 2,
		Material = 3,
		Visual = 4,
		Skeleton = 5,
		Animation = 6,
		CharacterVisual = 7,
		MaterialPreset = 8
	}

	enum NodeRole : byte
	{
		None = 0,
		TextureResource,
		VirtualTextureResource,
		MaterialResource,
		MaterialTex2D,
		MaterialVT,
		MaterialVec3,
		MaterialScalar,
		VisualResource,
		VisualObject,
		SkeletonResource,
		AnimationResource,
		CharVisualResource,
		CharVisualSlot,
		CharVisualOverrides,
		CharVisualVec3,
		CharVisualScalar,
		CharVisualPresets,
		CharVisualPresetObj,
		PresetResource,
		PresetContainer,
		PresetVec3,
		PresetScalar
	}

	public static ContentBank Build( IEnumerable<string> filePaths, Func<string, byte[]> readFile )
	{
		var watch = System.Diagnostics.Stopwatch.StartNew();
		var bank = new ContentBank();
		var parsed = 0;

		foreach ( var path in filePaths )
		{
			if ( !path.EndsWith( "_merged.lsf", StringComparison.OrdinalIgnoreCase ) )
				continue;

			if ( !path.Contains( "/Content/", StringComparison.OrdinalIgnoreCase ) )
				continue;

			if ( path.Contains( "/HLOD/", StringComparison.OrdinalIgnoreCase ) )
				continue;

			var data = readFile( path );
			if ( data is null || data.Length < 64 )
				continue;

			try
			{
				var lsf = LsfFile.Open( data );
				bank.Ingest( lsf );
				parsed++;
			}
			catch ( Exception ex ) when ( ex is InvalidDataException or NotSupportedException or IOException or ArgumentOutOfRangeException )
			{
				// Skip malformed or unsupported LSF files.
			}
		}

		Log.Info( $"[bg3] ContentBank indexed {parsed:N0} files in {watch.ElapsedMilliseconds}ms: {bank.Visuals.Count:N0} visuals, {bank.Materials.Count:N0} materials, {bank.Textures.Count:N0} textures, {bank.VirtualTextures.Count:N0} VTs, {bank.Skeletons.Count:N0} skeletons, {bank.AnimationsBySkeleton.Values.Sum( l => l.Count ):N0} gameplay anims, {bank.CharacterVisuals.Count:N0} char visuals, {bank.MaterialPresets.Count:N0} presets." );
		return bank;
	}

	/// <summary>Selects up to <paramref name="maxCount"/> core gameplay animations for a skeleton, balanced across categories.</summary>
	public List<AnimationDef> SelectCoreAnimations( string skeletonId, int maxCount = 24 )
	{
		if ( string.IsNullOrEmpty( skeletonId ) || !AnimationsBySkeleton.TryGetValue( skeletonId, out var all ) || all.Count == 0 )
			return [];

		static int Category( string name )
		{
			if ( name.Contains( "Idle", StringComparison.OrdinalIgnoreCase ) || name.Contains( "Standing", StringComparison.OrdinalIgnoreCase ) || name.Contains( "Still", StringComparison.OrdinalIgnoreCase ) ) return 0;
			if ( name.Contains( "Walk", StringComparison.OrdinalIgnoreCase ) ) return 1;
			if ( name.Contains( "Run", StringComparison.OrdinalIgnoreCase ) || name.Contains( "Sprint", StringComparison.OrdinalIgnoreCase ) ) return 2;
			if ( name.Contains( "Jump", StringComparison.OrdinalIgnoreCase ) || name.Contains( "Fall", StringComparison.OrdinalIgnoreCase ) ) return 3;
			if ( name.Contains( "Attack", StringComparison.OrdinalIgnoreCase ) || name.Contains( "Melee", StringComparison.OrdinalIgnoreCase ) ) return 4;
			if ( name.Contains( "Roar", StringComparison.OrdinalIgnoreCase ) || name.Contains( "Cast", StringComparison.OrdinalIgnoreCase ) || name.Contains( "Shout", StringComparison.OrdinalIgnoreCase ) ) return 5;
			if ( name.Contains( "Hit", StringComparison.OrdinalIgnoreCase ) || name.Contains( "Knock", StringComparison.OrdinalIgnoreCase ) ) return 6;
			if ( name.Contains( "Death", StringComparison.OrdinalIgnoreCase ) || name.Contains( "Die", StringComparison.OrdinalIgnoreCase ) || name.Contains( "Dead", StringComparison.OrdinalIgnoreCase ) ) return 7;
			if ( name.Contains( "Sit", StringComparison.OrdinalIgnoreCase ) || name.Contains( "Sleep", StringComparison.OrdinalIgnoreCase ) || name.Contains( "Lie", StringComparison.OrdinalIgnoreCase ) ) return 8;
			return 9;
		}

		var buckets = new List<AnimationDef>[10];
		for ( var i = 0; i < buckets.Length; i++ )
			buckets[i] = [];

		static bool IsPortraitOrScene( string name ) =>
			name.Contains( "_CC_Portrait", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "_SCENE_", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "_CIN_", StringComparison.OrdinalIgnoreCase );

		static int RigPriority( string name )
		{
			if ( name.Contains( "CAMBION_", StringComparison.OrdinalIgnoreCase ) || name.Contains( "Mizora", StringComparison.OrdinalIgnoreCase ) )
				return 2;
			return name.Contains( "_DFLT_", StringComparison.OrdinalIgnoreCase ) ? 0 : 1;
		}

		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var anim in all
			.Where( a => !IsPortraitOrScene( a.Name ) )
			.OrderBy( a => RigPriority( a.Name ) )
			.ThenBy( a => a.Name.Length ) )
		{
			if ( !seen.Add( anim.Name ) )
				continue;

			buckets[Category( anim.Name )].Add( anim );
		}

		// Round-robin across categories so models get Idle + Walk + Run + Jump + Attack + Hit + Death instead of 20 Idles.
		var selected = new List<AnimationDef>( Math.Min( maxCount, all.Count ) );
		var cursors = new int[buckets.Length];
		var added = true;
		while ( selected.Count < maxCount && added )
		{
			added = false;
			for ( var c = 0; c < buckets.Length && selected.Count < maxCount; c++ )
			{
				if ( cursors[c] < buckets[c].Count )
				{
					selected.Add( buckets[c][cursors[c]++] );
					added = true;
				}
			}
		}

		return selected;
	}

	void Ingest( LsfFile lsf )
	{
		var nodeCount = lsf.NodeCount;
		if ( nodeCount == 0 )
			return;

		var rootBanks = new BankKind[nodeCount];
		var roles = new NodeRole[nodeCount];
		var hasRelevant = false;

		for ( var i = 0; i < nodeCount; i++ )
		{
			var parent = lsf.NodeParent( i );
			if ( parent < 0 )
			{
				var name = lsf.NodeName( i );
				var kind = name switch
				{
					"TextureBank" => BankKind.Texture,
					"VirtualTextureBank" => BankKind.VirtualTexture,
					"MaterialBank" => BankKind.Material,
					"VisualBank" => BankKind.Visual,
					"SkeletonBank" => BankKind.Skeleton,
					"AnimationBank" => BankKind.Animation,
					"CharacterVisualBank" => BankKind.CharacterVisual,
					"MaterialPresetBank" => BankKind.MaterialPreset,
					_ => BankKind.None
				};
				rootBanks[i] = kind;
				if ( kind != BankKind.None )
					hasRelevant = true;
			}
			else if ( parent < nodeCount )
			{
				var grandParent = lsf.NodeParent( parent );
				if ( grandParent < 0 )
				{
					var bankKind = rootBanks[parent];
					if ( bankKind != BankKind.None && lsf.NodeName( i ) == "Resource" )
					{
						roles[i] = bankKind switch
						{
							BankKind.Texture => NodeRole.TextureResource,
							BankKind.VirtualTexture => NodeRole.VirtualTextureResource,
							BankKind.Material => NodeRole.MaterialResource,
							BankKind.Visual => NodeRole.VisualResource,
							BankKind.Skeleton => NodeRole.SkeletonResource,
							BankKind.Animation => NodeRole.AnimationResource,
							BankKind.CharacterVisual => NodeRole.CharVisualResource,
							BankKind.MaterialPreset => NodeRole.PresetResource,
							_ => NodeRole.None
						};
					}
				}
				else
				{
					var parentRole = roles[parent];
					if ( parentRole == NodeRole.MaterialResource )
					{
						roles[i] = lsf.NodeName( i ) switch
						{
							"Texture2DParameters" => NodeRole.MaterialTex2D,
							"VirtualTextureParameters" => NodeRole.MaterialVT,
							"Vector3Parameters" => NodeRole.MaterialVec3,
							"ScalarParameters" => NodeRole.MaterialScalar,
							_ => NodeRole.None
						};
					}
					else if ( parentRole == NodeRole.VisualResource && lsf.NodeName( i ) == "Objects" )
					{
						roles[i] = NodeRole.VisualObject;
					}
					else if ( parentRole == NodeRole.CharVisualResource )
					{
						roles[i] = lsf.NodeName( i ) switch
						{
							"Slots" => NodeRole.CharVisualSlot,
							"MaterialOverrides" => NodeRole.CharVisualOverrides,
							_ => NodeRole.None
						};
					}
					else if ( parentRole == NodeRole.CharVisualOverrides )
					{
						roles[i] = lsf.NodeName( i ) switch
						{
							"Vector3Parameters" => NodeRole.CharVisualVec3,
							"ScalarParameters" => NodeRole.CharVisualScalar,
							"MaterialPresets" => NodeRole.CharVisualPresets,
							_ => NodeRole.None
						};
					}
					else if ( parentRole == NodeRole.CharVisualPresets && lsf.NodeName( i ) == "Object" )
					{
						roles[i] = NodeRole.CharVisualPresetObj;
					}
					else if ( parentRole == NodeRole.PresetResource && lsf.NodeName( i ) == "Presets" )
					{
						roles[i] = NodeRole.PresetContainer;
					}
					else if ( parentRole == NodeRole.PresetContainer )
					{
						roles[i] = lsf.NodeName( i ) switch
						{
							"Vector3Parameters" => NodeRole.PresetVec3,
							"ScalarParameters" => NodeRole.PresetScalar,
							_ => NodeRole.None
						};
					}
				}
			}
		}

		if ( !hasRelevant )
			return;

		// Per-node scratch dictionaries only for nodes that have a relevant role.
		var nodeIds = new Dictionary<int, string>();
		var nodeNames = new Dictionary<int, string>();
		var nodeSources = new Dictionary<int, string>();
		var nodeGtex = new Dictionary<int, string>();
		var nodeParamName = new Dictionary<int, string>();
		var nodeEnabled = new Dictionary<int, bool>();
		var nodeVec3 = new Dictionary<int, Vector3>();
		var nodeFloat = new Dictionary<int, float>();
		var nodeMatId = new Dictionary<int, string>();
		var nodeObjId = new Dictionary<int, string>();
		var nodeSkelRes = new Dictionary<int, string>();
		var nodeBaseVis = new Dictionary<int, string>();
		var nodeBodySetVis = new Dictionary<int, string>();
		var nodeSlot = new Dictionary<int, string>();
		var nodeVisRes = new Dictionary<int, string>();
		var nodePresetRes = new Dictionary<int, string>();

		var attrCount = lsf.AttributeCount;
		for ( var i = 0; i < attrCount; i++ )
		{
			var node = lsf.AttributeNode( i );
			if ( (uint)node >= (uint)nodeCount )
				continue;

			var role = roles[node];
			if ( role == NodeRole.None )
				continue;

			var attrName = lsf.AttributeName( i );
			switch ( attrName )
			{
				case "ID":
				{
					var val = lsf.ReadString( i );
					if ( !string.IsNullOrEmpty( val ) )
						nodeIds[node] = val;
					break;
				}
				case "Name":
				{
					var val = lsf.ReadString( i );
					if ( !string.IsNullOrEmpty( val ) )
						nodeNames[node] = val;
					break;
				}
				case "SourceFile":
				{
					var val = lsf.ReadString( i );
					if ( !string.IsNullOrEmpty( val ) )
						nodeSources[node] = val;
					break;
				}
				case "GTexFileName":
				{
					var val = lsf.ReadString( i );
					if ( !string.IsNullOrEmpty( val ) )
						nodeGtex[node] = val;
					break;
				}
				case "ParameterName":
				case "Parameter":
				{
					var val = lsf.ReadString( i );
					if ( !string.IsNullOrEmpty( val ) )
						nodeParamName[node] = val;
					break;
				}
				case "Enabled":
				{
					var val = lsf.ReadBool( i );
					if ( val.HasValue )
						nodeEnabled[node] = val.Value;
					break;
				}
				case "Value":
				{
					if ( role is NodeRole.MaterialVec3 or NodeRole.CharVisualVec3 or NodeRole.PresetVec3 )
					{
						var v = lsf.ReadVector3( i );
						if ( v.HasValue )
							nodeVec3[node] = v.Value;
					}
					else if ( role is NodeRole.MaterialScalar or NodeRole.CharVisualScalar or NodeRole.PresetScalar )
					{
						var f = lsf.ReadFloat( i );
						if ( f.HasValue )
							nodeFloat[node] = f.Value;
					}
					break;
				}
				case "MaterialID":
				{
					var val = lsf.ReadString( i );
					if ( !string.IsNullOrEmpty( val ) )
						nodeMatId[node] = val;
					break;
				}
				case "ObjectID":
				{
					var val = lsf.ReadString( i );
					if ( !string.IsNullOrEmpty( val ) )
						nodeObjId[node] = val;
					break;
				}
				case "SkeletonResource":
				{
					var val = lsf.ReadString( i );
					if ( !string.IsNullOrEmpty( val ) )
						nodeSkelRes[node] = val;
					break;
				}
				case "BaseVisual":
				{
					var val = lsf.ReadString( i );
					if ( !string.IsNullOrEmpty( val ) )
						nodeBaseVis[node] = val;
					break;
				}
				case "BodySetVisual":
				{
					var val = lsf.ReadString( i );
					if ( !string.IsNullOrEmpty( val ) )
						nodeBodySetVis[node] = val;
					break;
				}
				case "Slot":
				{
					var val = lsf.ReadString( i );
					if ( !string.IsNullOrEmpty( val ) )
						nodeSlot[node] = val;
					break;
				}
				case "VisualResource":
				{
					var val = lsf.ReadString( i );
					if ( !string.IsNullOrEmpty( val ) )
						nodeVisRes[node] = val;
					break;
				}
				case "MaterialPresetResource":
				{
					var val = lsf.ReadString( i );
					if ( !string.IsNullOrEmpty( val ) )
						nodePresetRes[node] = val;
					break;
				}
			}
		}

		// First pass: register resources (Textures, VirtualTextures, Materials, Visuals, CharacterVisuals, MaterialPresets).
		var materialByNode = new Dictionary<int, MaterialDef>();
		var visualByNode = new Dictionary<int, VisualDef>();
		var charVisByNode = new Dictionary<int, CharacterVisualDef>();
		var presetByNode = new Dictionary<int, MaterialPresetDef>();

		for ( var i = 0; i < nodeCount; i++ )
		{
			switch ( roles[i] )
			{
				case NodeRole.TextureResource:
					if ( nodeIds.TryGetValue( i, out var texId ) && nodeSources.TryGetValue( i, out var texSrc ) )
						Textures[texId] = texSrc;
					break;

				case NodeRole.VirtualTextureResource:
					if ( nodeIds.TryGetValue( i, out var vtId ) && nodeGtex.TryGetValue( i, out var gtex ) && gtex.Length == 32 )
						VirtualTextures[vtId] = gtex;
					break;

				case NodeRole.MaterialResource:
					if ( nodeIds.TryGetValue( i, out var matId ) )
					{
						var def = new MaterialDef
						{
							Id = matId,
							Name = nodeNames.GetValueOrDefault( i ),
							ShaderFile = nodeSources.GetValueOrDefault( i )
						};
						Materials[matId] = def;
						materialByNode[i] = def;
					}
					break;

				case NodeRole.VisualResource:
					if ( nodeSources.TryGetValue( i, out var visSrc ) && visSrc.EndsWith( ".gr2", StringComparison.OrdinalIgnoreCase ) )
					{
						if ( !Visuals.TryGetValue( visSrc, out var vis ) )
						{
							vis = new VisualDef { SourceFile = visSrc };
							Visuals[visSrc] = vis;
							var fileName = System.IO.Path.GetFileName( visSrc );
							if ( !string.IsNullOrEmpty( fileName ) )
								VisualsByFileName.TryAdd( fileName, vis );
						}
						if ( nodeIds.TryGetValue( i, out var visId ) )
							VisualsById[visId] = visSrc;
						if ( string.IsNullOrEmpty( vis.SkeletonResource ) && nodeSkelRes.TryGetValue( i, out var visSkel ) )
							vis.SkeletonResource = visSkel;
						visualByNode[i] = vis;
					}
					break;

				case NodeRole.SkeletonResource:
					if ( nodeIds.TryGetValue( i, out var skelId ) && nodeSources.TryGetValue( i, out var skelSrc ) )
						Skeletons[skelId] = skelSrc;
					break;

				case NodeRole.AnimationResource:
					if ( nodeSkelRes.TryGetValue( i, out var animSkel )
						&& nodeSources.TryGetValue( i, out var animSrc )
						&& animSrc.EndsWith( ".gr2", StringComparison.OrdinalIgnoreCase )
						&& !IsCinematicOrDialogAnim( animSrc ) )
					{
						var animName = nodeNames.GetValueOrDefault( i ) ?? System.IO.Path.GetFileNameWithoutExtension( animSrc );
						if ( !AnimationsBySkeleton.TryGetValue( animSkel, out var list ) )
							AnimationsBySkeleton[animSkel] = list = [];
						list.Add( new AnimationDef( animName, animSrc, animSkel ) );
					}
					break;

				case NodeRole.CharVisualResource:
					if ( nodeIds.TryGetValue( i, out var cvId ) )
					{
						var cv = new CharacterVisualDef
						{
							Id = cvId,
							Name = nodeNames.GetValueOrDefault( i ),
							BaseVisual = nodeBaseVis.GetValueOrDefault( i ),
							BodySetVisual = nodeBodySetVis.GetValueOrDefault( i )
						};
						CharacterVisuals[cvId] = cv;
						if ( !string.IsNullOrEmpty( cv.Name ) )
							CharacterVisualsByName.TryAdd( cv.Name, cv );
						charVisByNode[i] = cv;
					}
					break;

				case NodeRole.PresetResource:
					if ( nodeIds.TryGetValue( i, out var prId ) )
					{
						var pr = new MaterialPresetDef
						{
							Id = prId,
							Name = nodeNames.GetValueOrDefault( i )
						};
						MaterialPresets[prId] = pr;
						presetByNode[i] = pr;
					}
					break;
			}
		}

		// Second pass: attach child parameters/slots to Materials, Visuals, CharacterVisuals, and MaterialPresets.
		for ( var i = 0; i < nodeCount; i++ )
		{
			var role = roles[i];
			if ( role is NodeRole.None or NodeRole.TextureResource or NodeRole.VirtualTextureResource or NodeRole.MaterialResource or NodeRole.VisualResource or NodeRole.SkeletonResource or NodeRole.AnimationResource or NodeRole.CharVisualResource or NodeRole.CharVisualOverrides or NodeRole.CharVisualPresets or NodeRole.PresetResource or NodeRole.PresetContainer )
				continue;

			var parent = lsf.NodeParent( i );

			if ( role == NodeRole.CharVisualSlot )
			{
				if ( charVisByNode.TryGetValue( parent, out var cv ) && nodeSlot.TryGetValue( i, out var slot ) && nodeVisRes.TryGetValue( i, out var vr ) )
					cv.Slots.Add( new CharacterSlot( slot, vr ) );
				continue;
			}

			if ( role is NodeRole.CharVisualVec3 or NodeRole.CharVisualScalar )
			{
				var owner = lsf.NodeParent( parent );
				if ( charVisByNode.TryGetValue( owner, out var cv ) && ( !nodeEnabled.TryGetValue( i, out var en ) || en ) && nodeParamName.TryGetValue( i, out var pn ) )
				{
					if ( role == NodeRole.CharVisualVec3 && nodeVec3.TryGetValue( i, out var v3 ) )
						cv.Vectors[pn] = v3;
					else if ( role == NodeRole.CharVisualScalar && nodeFloat.TryGetValue( i, out var fl ) )
						cv.Scalars[pn] = fl;
				}
				continue;
			}

			if ( role == NodeRole.CharVisualPresetObj )
			{
				var owner = lsf.NodeParent( lsf.NodeParent( parent ) );
				if ( charVisByNode.TryGetValue( owner, out var cv ) && nodePresetRes.TryGetValue( i, out var prId ) )
					cv.PresetIds.Add( prId );
				continue;
			}

			if ( role is NodeRole.PresetVec3 or NodeRole.PresetScalar )
			{
				var owner = lsf.NodeParent( parent );
				if ( presetByNode.TryGetValue( owner, out var pr ) && ( !nodeEnabled.TryGetValue( i, out var en ) || en ) && nodeParamName.TryGetValue( i, out var pn ) )
				{
					if ( role == NodeRole.PresetVec3 && nodeVec3.TryGetValue( i, out var v3 ) )
						pr.Vectors[pn] = v3;
					else if ( role == NodeRole.PresetScalar && nodeFloat.TryGetValue( i, out var fl ) )
						pr.Scalars[pn] = fl;
				}
				continue;
			}

			if ( role == NodeRole.VisualObject )
			{
				if ( visualByNode.TryGetValue( parent, out var vis ) && nodeMatId.TryGetValue( i, out var matId ) )
				{
					vis.FirstMaterialId ??= matId;

					if ( nodeObjId.TryGetValue( i, out var objId ) )
					{
						var (meshName, meshIndex) = ParseObjectId( objId );
						if ( !string.IsNullOrEmpty( meshName ) )
							vis.MeshMaterials.TryAdd( meshName, matId );
						if ( meshIndex >= 0 )
							vis.IndexMaterials.TryAdd( meshIndex, matId );
					}
				}
				continue;
			}

			if ( !materialByNode.TryGetValue( parent, out var mat ) )
				continue;

			var enabled = !nodeEnabled.TryGetValue( i, out var flag ) || flag;
			if ( !enabled )
				continue;

			if ( !nodeParamName.TryGetValue( i, out var paramName ) )
				continue;

			switch ( role )
			{
				case NodeRole.MaterialTex2D:
					if ( nodeIds.TryGetValue( i, out var texRef ) )
						mat.Texture2Ds[paramName] = texRef;
					break;

				case NodeRole.MaterialVT:
					if ( nodeIds.TryGetValue( i, out var vtRef ) )
						mat.VirtualTextures[paramName] = vtRef;
					break;

				case NodeRole.MaterialVec3:
					if ( nodeVec3.TryGetValue( i, out var vec ) )
						mat.Vectors[paramName] = vec;
					break;

				case NodeRole.MaterialScalar:
					if ( nodeFloat.TryGetValue( i, out var flt ) )
						mat.Scalars[paramName] = flt;
					break;
			}
		}
	}

	static bool IsCinematicOrDialogAnim( string path ) =>
		path.Contains( "_CINE_", StringComparison.OrdinalIgnoreCase )
		|| path.Contains( "/Cine/", StringComparison.OrdinalIgnoreCase )
		|| path.Contains( "/Dialog", StringComparison.OrdinalIgnoreCase )
		|| path.Contains( "/Story/", StringComparison.OrdinalIgnoreCase )
		|| path.Contains( "_CUTSCENE_", StringComparison.OrdinalIgnoreCase )
		|| path.Contains( "/Voice/", StringComparison.OrdinalIgnoreCase );

	/// <summary>
	/// Parses BG3's ObjectID format "<c>FileName.MeshName.Index</c>" into (MeshName, Index).
	/// </summary>
	static (string MeshName, int Index) ParseObjectId( string objectId )
	{
		var firstDot = objectId.IndexOf( '.' );
		var lastDot = objectId.LastIndexOf( '.' );

		if ( firstDot < 0 )
			return (objectId, -1);

		if ( firstDot == lastDot )
		{
			return int.TryParse( objectId[( firstDot + 1 )..], out var idx )
				? (objectId[..firstDot], idx)
				: (objectId[( firstDot + 1 )..], -1);
		}

		var meshName = objectId[( firstDot + 1 )..lastDot];
		var index = int.TryParse( objectId[( lastDot + 1 )..], out var parsed ) ? parsed : -1;
		return (meshName, index);
	}
}
