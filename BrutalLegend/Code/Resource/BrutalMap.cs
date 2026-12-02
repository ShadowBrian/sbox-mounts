using System;
using System.Globalization;
using System.Text;

namespace BrutalLegend;

public readonly record struct TileRegion( int MinX, int MaxX, int MinY, int MaxY )
{
	public bool Contains( int x, int y ) => x >= MinX && x <= MaxX && y >= MinY && y <= MaxY;
}

/// <summary>
/// Loads a Brütal Legend <c>LevelData</c> map into an s&amp;box scene: builds the merged terrain
/// mesh with static collision, spawns placed world props, and adds default lighting and a spawn point.
/// </summary>
public sealed class BrutalMap( BudhaEntry entry, TileRegion? region = null ) : SceneLoader<BrutalLegendMount>
{
	const int HeightfieldSize = 512;
	const int HeightfieldPixels = HeightfieldSize * HeightfieldSize;
	const float HeightQuantization = 65535f;
	const long MaxMergedVertices = 700_000;

	static readonly string[] MeshPathPrefixes =
	[
		"environments/", "buildings/", "characters/", "vehicles/", "props/",
		"dlc/", "dlc1/", "dlc2/", "effects/", "particles/", "rendering/"
	];

	sealed class Tile
	{
		public Vector3 Center;
		public Vector3 Scale;
		public ushort[] Heights;
		public string PlacedPath;
		public string VisualPath;
		public string RndTilePath;
	}

	sealed class TerrainLayerInfo
	{
		public Texture Diffuse;
		public Texture Normal;
		public bool NormalDxt5;
		public Vector3 Color = Vector3.One;
		public float Roughness = 0.85f;
		public float NormalScale = 1.0f;
		public float Tiling = 12.0f;
	}

	readonly record struct ObjectPlacement( string Mesh, Vector3 Position, Rotation Rotation, float Scale );

	protected override void BuildScene()
	{
		if ( !TryParseTiles( out var tiles, out var extraObjectPaths ) || tiles.Count == 0 )
			return;

		// Recenter the map on the origin.
		float minX = tiles.Min( t => t.Center.x - t.Scale.x * 0.5f );
		float maxX = tiles.Max( t => t.Center.x + t.Scale.x * 0.5f );
		float minZ = tiles.Min( t => t.Center.z - t.Scale.z * 0.5f );
		float maxZ = tiles.Max( t => t.Center.z + t.Scale.z * 0.5f );
		var mapCenter = new Vector3( (minX + maxX) * 0.5f, 0f, (minZ + maxZ) * 0.5f );
		var worldRegion = (minX, maxX, minZ, maxZ);

		var (terrainModel, bounds, spawnZ) = BuildTerrainModel( tiles, mapCenter );
		if ( terrainModel is not null )
		{
			var terrainGo = new GameObject( true, "Terrain" );
			terrainGo.AddComponent<ModelRenderer>().Model = terrainModel;

			var collider = terrainGo.AddComponent<ModelCollider>();
			collider.Model = terrainModel;
			collider.Static = true;
		}

		var placements = ParsePlacements( tiles, extraObjectPaths, mapCenter, worldRegion );
		var focusPoint = ChooseFocusPoint( placements );

		BuildObjects( placements, focusPoint );
		BuildLighting();
		BuildSpawnPoint( focusPoint, spawnZ, bounds );
	}

	(Model model, BBox bounds, float? spawnZ) BuildTerrainModel( List<Tile> tiles, Vector3 mapCenter )
	{
		int step = 8;
		int side = HeightfieldSize / step + 1;

		while ( step < 64 )
		{
			side = HeightfieldSize / step + 1;
			long estimate = (long)tiles.Count * side * side;
			if ( estimate <= MaxMergedVertices )
				break;
			step *= 2;
		}

		side = HeightfieldSize / step + 1;

		// Average shared tile edge heights so the merged mesh has no visible cracks.
		var edgeHeights = new Dictionary<(int x, int z), (float sum, int count)>();
		foreach ( var tile in tiles )
		{
			for ( int z = 0; z < side; z++ )
			{
				float fz = z / (float)(side - 1);
				int hz = (int)MathF.Round( fz * (HeightfieldSize - 1) );

				for ( int x = 0; x < side; x++ )
				{
					if ( x != 0 && x != side - 1 && z != 0 && z != side - 1 )
						continue;

					float fx = x / (float)(side - 1);
					int hx = (int)MathF.Round( fx * (HeightfieldSize - 1) );
					float bx = tile.Center.x + (fx - 0.5f) * tile.Scale.x - mapCenter.x;
					float bz = tile.Center.z + (fz - 0.5f) * tile.Scale.z - mapCenter.z;
					float by = tile.Center.y + SampleHeight( tile, hx, hz );

					var key = ((int)MathF.Round( bx * 100f ), (int)MathF.Round( bz * 100f ));
					if ( edgeHeights.TryGetValue( key, out var existing ) )
						edgeHeights[key] = (existing.sum + by, existing.count + 1);
					else
						edgeHeights[key] = (by, 1);
				}
			}
		}

		bool perTileMaterials = tiles.Count <= 128;
		var allPositions = new List<Vector3>( tiles.Count * side * side );
		var allIndices = new List<int>( tiles.Count * (side - 1) * (side - 1) * 6 );
		var mergedVertices = perTileMaterials ? null : new List<SimpleVertex>( tiles.Count * side * side );
		var builder = Model.Builder.WithName( entry.FullPath + "_terrain" );

		foreach ( var tile in tiles )
		{
			int globalBase = allPositions.Count;
			var tileVerts = perTileMaterials ? new SimpleVertex[side * side] : null;
			var tilePositions = perTileMaterials ? new Vector3[side * side] : null;
			var tileIndices = perTileMaterials ? new int[(side - 1) * (side - 1) * 6] : null;

			for ( int z = 0; z < side; z++ )
			{
				float fz = z / (float)(side - 1);
				int hz = (int)MathF.Round( fz * (HeightfieldSize - 1) );

				for ( int x = 0; x < side; x++ )
				{
					float fx = x / (float)(side - 1);
					int hx = (int)MathF.Round( fx * (HeightfieldSize - 1) );

					float h = SampleHeight( tile, hx, hz );
					float bx = tile.Center.x + (fx - 0.5f) * tile.Scale.x - mapCenter.x;
					float bz = tile.Center.z + (fz - 0.5f) * tile.Scale.z - mapCenter.z;
					float by = tile.Center.y + h;

					if ( x == 0 || x == side - 1 || z == 0 || z == side - 1 )
					{
						var key = ((int)MathF.Round( bx * 100f ), (int)MathF.Round( bz * 100f ));
						if ( edgeHeights.TryGetValue( key, out var edge ) && edge.count > 0 )
							by = edge.sum / edge.count;
					}

					float worldPerPixelX = tile.Scale.x / (HeightfieldSize - 1);
					float worldPerPixelZ = tile.Scale.z / (HeightfieldSize - 1);
					float dhdx = (SampleHeight( tile, hx + step, hz ) - SampleHeight( tile, hx - step, hz ))
						/ (2f * step * worldPerPixelX);
					float dhdz = (SampleHeight( tile, hx, hz + step ) - SampleHeight( tile, hx, hz - step ))
						/ (2f * step * worldPerPixelZ);
					var normal = new Vector3( -dhdx, 1f, -dhdz ).Normal;
					var tangent = new Vector3( 1f, dhdx, 0f ).Normal;

					var position = BrutalLegendMount.ConvertPos( new Vector3( bx, by, bz ) );
					var uv = perTileMaterials ? new Vector2( fx, fz ) : new Vector2( bx, bz ) / 64f;
					var vert = new SimpleVertex(
						position,
						BrutalLegendMount.ConvertDir( normal ),
						BrutalLegendMount.ConvertDir( tangent ),
						uv );

					if ( perTileMaterials )
					{
						int vi = z * side + x;
						tileVerts[vi] = vert;
						tilePositions[vi] = position;
					}
					else
					{
						mergedVertices.Add( vert );
					}

					allPositions.Add( position );
				}
			}

			int ti = 0;
			for ( int z = 0; z < side - 1; z++ )
			{
				for ( int x = 0; x < side - 1; x++ )
				{
					int la = z * side + x;
					int lb = la + 1;
					int lc = la + side;
					int ld = lc + 1;

					if ( perTileMaterials )
					{
						tileIndices[ti++] = la; tileIndices[ti++] = lc; tileIndices[ti++] = lb;
						tileIndices[ti++] = lb; tileIndices[ti++] = lc; tileIndices[ti++] = ld;
					}

					allIndices.Add( globalBase + la ); allIndices.Add( globalBase + lc ); allIndices.Add( globalBase + lb );
					allIndices.Add( globalBase + lb ); allIndices.Add( globalBase + lc ); allIndices.Add( globalBase + ld );
				}
			}

			if ( perTileMaterials )
			{
				var tileMat = CreateTileTerrainMaterial( tile );
				var tileMesh = new Mesh( tileMat );
				tileMesh.CreateVertexBuffer( tileVerts.Length, tileVerts );
				tileMesh.CreateIndexBuffer( tileIndices.Length, tileIndices );
				tileMesh.Bounds = BBox.FromPoints( tilePositions );
				builder.AddMesh( tileMesh );
			}
		}

		var bounds = BBox.FromPoints( allPositions.ToArray() );

		if ( !perTileMaterials )
		{
			var material = CreateFallbackTerrainMaterial();
			var mesh = new Mesh( material );
			var vertexArray = mergedVertices.ToArray();
			var indexArray = allIndices.ToArray();
			mesh.CreateVertexBuffer( vertexArray.Length, vertexArray );
			mesh.CreateIndexBuffer( indexArray.Length, indexArray );
			mesh.Bounds = bounds;
			builder.AddMesh( mesh );
		}

		try
		{
			builder.AddCollisionMesh( allPositions, allIndices );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Terrain collision build failed {entry.FullPath}: {e.Message}" );
		}

		// Find terrain height nearest the recentered origin (0, 0) for a clean spawn point.
		float? spawnZ = null;
		float bestDistSq = float.MaxValue;
		foreach ( var pos in allPositions )
		{
			float dSq = pos.x * pos.x + pos.y * pos.y;
			if ( dSq < bestDistSq )
			{
				bestDistSq = dSq;
				spawnZ = pos.z;
			}
		}

		return (builder.Create(), bounds, spawnZ);
	}

	static Vector3? ChooseFocusPoint( List<ObjectPlacement> placements )
	{
		if ( placements.Count == 0 )
			return null;

		// If there are already plenty of objects near the map center, keep focus at origin.
		int nearOrigin = 0;
		foreach ( var p in placements )
		{
			if ( p.Position.x * p.Position.x + p.Position.y * p.Position.y < 6000f * 6000f )
				nearOrigin++;
		}
		if ( nearOrigin >= 12 )
			return Vector3.Zero;

		// Otherwise focus on the median placement (e.g. Motor Forge interior offset from origin).
		var xs = placements.Select( p => p.Position.x ).OrderBy( v => v ).ToArray();
		var ys = placements.Select( p => p.Position.y ).OrderBy( v => v ).ToArray();
		var zs = placements.Select( p => p.Position.z ).OrderBy( v => v ).ToArray();
		int mid = xs.Length / 2;
		return new Vector3( xs[mid], ys[mid], zs[mid] );
	}

	void BuildObjects( List<ObjectPlacement> placements, Vector3? focusPoint )
	{
		if ( placements.Count == 0 )
			return;

		var anchor = focusPoint ?? Vector3.Zero;

		// Prioritize objects closest to the spawn/focus area, then major structures over clutter.
		placements.Sort( ( a, b ) =>
		{
			float da = (a.Position - anchor).LengthSquared;
			float db = (b.Position - anchor).LengthSquared;
			int cmp = da.CompareTo( db );
			return cmp != 0 ? cmp : ObjectPriority( a.Mesh ).CompareTo( ObjectPriority( b.Mesh ) );
		} );

		var models = new Dictionary<string, Model>( StringComparer.OrdinalIgnoreCase );
		var container = new GameObject( true, "WorldObjects" );

		foreach ( var item in placements )
		{
			if ( !models.TryGetValue( item.Mesh, out var model ) )
			{
				model = Model.Load( $"mount://{Host.Ident}/{item.Mesh}.vmdl" );
				models[item.Mesh] = model;
			}

			if ( model is null || !model.IsValid || model == Model.Error )
				continue;

			var go = new GameObject( true, System.IO.Path.GetFileNameWithoutExtension( item.Mesh ) );
			go.Parent = container;
			go.WorldPosition = item.Position;
			go.WorldRotation = item.Rotation;
			go.WorldScale = Vector3.One * item.Scale;
			go.AddComponent<ModelRenderer>().Model = model;

			if ( model.Physics is not null )
			{
				var col = go.AddComponent<ModelCollider>();
				col.Model = model;
				col.Static = true;
			}
		}
	}

	static int ObjectPriority( string meshPath )
	{
		if ( meshPath.StartsWith( "buildings/", StringComparison.OrdinalIgnoreCase ) ) return 0;
		if ( meshPath.StartsWith( "environments/", StringComparison.OrdinalIgnoreCase ) ) return 1;
		if ( meshPath.StartsWith( "dlc1/environments/", StringComparison.OrdinalIgnoreCase ) ) return 1;
		if ( meshPath.StartsWith( "props/", StringComparison.OrdinalIgnoreCase ) ) return 2;
		return 3;
	}

	static void BuildLighting()
	{
		var sun = new GameObject( true, "Sun" );
		sun.WorldRotation = new Angles( 50f, 35f, 0f ).ToRotation();

		var light = sun.AddComponent<DirectionalLight>();
		light.LightColor = new Color( 1.0f, 0.94f, 0.85f );
		light.SkyColor = new Color( 0.45f, 0.52f, 0.65f );

		var sky = new GameObject( true, "Sky" );
		sky.AddComponent<SkyBox2D>();
	}

	static void BuildSpawnPoint( Vector3? focusPoint, float? spawnZ, BBox bounds )
	{
		var go = new GameObject( true, "SpawnPoint" );
		if ( focusPoint is { } fp && fp != Vector3.Zero )
		{
			go.WorldPosition = new Vector3( fp.x, fp.y, fp.z + 128f );
		}
		else
		{
			float z = spawnZ.HasValue ? spawnZ.Value + 64f : bounds.Maxs.z + 128f;
			go.WorldPosition = new Vector3( 0f, 0f, z );
		}

		go.AddComponent<SpawnPoint>();
		go.Tags.Add( "spawn", "info_player_start" );
	}

	bool TryParseTiles( out List<Tile> tiles, out List<string> extraObjectPaths )
	{
		tiles = [];
		extraObjectPaths = [];

		byte[] data;
		try
		{
			data = entry.GetData();
		}
		catch ( Exception e )
		{
			Log.Warning( $"LevelData read failed {entry.FullPath}: {e.Message}" );
			return false;
		}

		if ( data is null || data.Length < 16 )
			return false;

		var text = Encoding.ASCII.GetString( data );
		int bodyStart = text.IndexOf( "LevelData{", StringComparison.Ordinal );
		if ( bodyStart >= 0 )
			text = text[bodyStart..];

		// Collect GlobalObjects and base PodScopes (e.g. worlds/continent3/scope/bladehenge_base).
		var globalRef = BrutalMaterial.ParseRef( text, "GlobalObjects" );
		if ( !string.IsNullOrWhiteSpace( globalRef ) )
			extraObjectPaths.Add( globalRef );

		var worldPrefix = entry.FullPath.Replace( '\\', '/' );
		int lastSlash = worldPrefix.LastIndexOf( '/' );
		if ( lastSlash > 0 )
		{
			var scopePrefix = worldPrefix[..lastSlash] + "/scope/";
			foreach ( var scopeEntry in Host.GetFilesUnder( scopePrefix, "ObjectData" ) )
			{
				if ( scopeEntry.FullPath.EndsWith( "_base", StringComparison.OrdinalIgnoreCase )
					|| scopeEntry.FullPath.EndsWith( "_1000_start", StringComparison.OrdinalIgnoreCase ) )
					extraObjectPaths.Add( scopeEntry.FullPath );
			}
		}

		// continent3 repeats each tile index across 17 story states. Prefer "1000_start_objects"
		// (the actual start-of-game world containing Bladehenge's giant sword, bridges, and story
		// landmarks) over the bare "base_objects" template, ignoring later story-phase deltas.
		var tileByIndex = new Dictionary<(int x, int y), (Tile tile, int priority)>();
		int search = 0;
		while ( true )
		{
			search = text.IndexOf( "TileData{", search, StringComparison.Ordinal );
			if ( search < 0 )
				break;

			int end = text.IndexOf( "};", search, StringComparison.Ordinal );
			if ( end < 0 )
				break;

			var body = text[(search + "TileData{".Length)..end];
			search = end + 2;

			var indexRef = Field( body, "Index" );
			bool hasIndex = TryParseInt2( indexRef, out int ix, out int iy );
			if ( hasIndex && region is { } r && !r.Contains( ix, iy ) )
				continue;

			var placedPath = Field( body, "PlacedObjects" )?.TrimStart( '@' );
			int priority = StoryStatePriority( placedPath );
			if ( hasIndex && tileByIndex.TryGetValue( (ix, iy), out var existing ) && priority <= existing.priority )
				continue;

			var heightRef = Field( body, "Heightfield" );
			var centerRef = Field( body, "Center" );
			var scaleRef = Field( body, "Scale" );
			var visualRef = Field( body, "VisualObjects" );
			var rndRef = Field( body, "RndTileData" );

			if ( string.IsNullOrWhiteSpace( heightRef ) || heightRef == "@" )
				continue;
			if ( !TryParseVec3( centerRef, out var center ) || !TryParseVec3( scaleRef, out var scale ) )
				continue;

			var heightEntry = Host.GetFile( heightRef.TrimStart( '@' ), "Heightfield" );
			if ( heightEntry is null )
				continue;

			byte[] heightBytes;
			try
			{
				heightBytes = heightEntry.GetData();
			}
			catch ( Exception e )
			{
				Log.Warning( $"Heightfield read failed {heightEntry.FullPath}: {e.Message}" );
				continue;
			}

			if ( heightBytes is null || heightBytes.Length < HeightfieldPixels * 2 )
				continue;

			var heights = new ushort[HeightfieldPixels];
			Buffer.BlockCopy( heightBytes, 0, heights, 0, HeightfieldPixels * 2 );

			var tile = new Tile
			{
				Center = center,
				Scale = scale,
				Heights = heights,
				PlacedPath = placedPath,
				VisualPath = visualRef?.TrimStart( '@' ),
				RndTilePath = rndRef?.TrimStart( '@' )
			};

			if ( hasIndex )
				tileByIndex[(ix, iy)] = (tile, priority);
			else
				tiles.Add( tile );
		}

		foreach ( var entryTile in tileByIndex.Values )
			tiles.Add( entryTile.tile );

		return true;
	}

	static int StoryStatePriority( string placedPath )
	{
		if ( string.IsNullOrEmpty( placedPath ) ) return 0;
		if ( placedPath.EndsWith( "/1000_start_objects", StringComparison.OrdinalIgnoreCase ) ) return 3;
		if ( placedPath.EndsWith( "/base_objects", StringComparison.OrdinalIgnoreCase ) ) return 2;
		return 1;
	}

	List<ObjectPlacement> ParsePlacements(
		List<Tile> tiles,
		List<string> extraObjectPaths,
		Vector3 mapCenter,
		(float minX, float maxX, float minZ, float maxZ) worldRegion )
	{
		var placements = new List<ObjectPlacement>();
		var seen = new HashSet<(string mesh, int x, int y, int z)>();
		var clipBounds = region.HasValue ? worldRegion : ((float, float, float, float)?)null;

		foreach ( var tile in tiles )
		{
			// PlacedObjects (base_objects) store positions relative to tile.Center ([-256..+256]).
			// VisualObjects (base_visuals) are per-tile visibility lists in world space that repeat
			// the same landmarks across neighboring tiles, so clip and deduplicate them.
			ParseObjectData( tile.PlacedPath, tile.Center, mapCenter, null, seen, placements );
			ParseObjectData( tile.VisualPath, Vector3.Zero, mapCenter, clipBounds, seen, placements );
		}

		// GlobalObjects and *_base PodScopes store world-space prototype entities; clip to region.
		foreach ( var extraPath in extraObjectPaths )
			ParseObjectData( extraPath, Vector3.Zero, mapCenter, clipBounds, seen, placements );

		return placements;
	}

	void ParseObjectData(
		string objectPath,
		Vector3 baseOffset,
		Vector3 mapCenter,
		(float minX, float maxX, float minZ, float maxZ)? clipBounds,
		HashSet<(string mesh, int x, int y, int z)> seen,
		List<ObjectPlacement> placements )
	{
		if ( string.IsNullOrWhiteSpace( objectPath ) )
			return;

		var entryObj = Host.GetFile( objectPath, "ObjectData" );
		if ( entryObj is null )
			return;

		byte[] data;
		try { data = entryObj.GetData(); }
		catch { return; }

		if ( data is null )
			return;

		// 1. Exact "hsem" mesh instance chunks:
		//    "hsem" + int32 count, followed by `count` records of:
		//    [pos3 (12)][quat4 (16)][scale (4)][flags (4)][unk (4)][int32 pathLen (4)][path (pathLen)][crc (4)]
		int p = 0;
		while ( p + 8 <= data.Length )
		{
			if ( data[p] != 'h' || data[p + 1] != 's' || data[p + 2] != 'e' || data[p + 3] != 'm' )
			{
				p++;
				continue;
			}

			int count = BitConverter.ToInt32( data, p + 4 );
			if ( count < 1 || count > 10000 )
			{
				p += 4;
				continue;
			}

			int q = p + 8;
			bool ok = true;
			for ( int i = 0; i < count; i++ )
			{
				if ( q + 44 > data.Length )
				{
					ok = false;
					break;
				}

				var position = ReadVec3( data, q );
				var rotation = ReadQuat( data, q + 12 );
				float scale = BitConverter.ToSingle( data, q + 28 );
				int pathLen = BitConverter.ToInt32( data, q + 40 );
				q += 44;

				if ( pathLen < 1 || pathLen > 512 || q + pathLen + 4 > data.Length )
				{
					ok = false;
					break;
				}

				var meshPath = Encoding.ASCII.GetString( data, q, pathLen ).TrimEnd( '\0' ).Replace( '\\', '/' );
				q += pathLen + 4;

				if ( meshPath.EndsWith( ".mesh", StringComparison.OrdinalIgnoreCase ) )
					meshPath = meshPath[..^5];
				else if ( meshPath.EndsWith( ".dae", StringComparison.OrdinalIgnoreCase ) )
					meshPath = meshPath[..^4];

				if ( Host.GetFile( meshPath, "Mesh" ) is not null )
					TryAddPlacement( meshPath, position, rotation, scale, baseOffset, mapCenter, clipBounds, seen, placements );
			}

			p = ok ? q : p + 4;
		}

		// 2. Prototype entities (in GlobalObjects, PodScopes, and tile PlacedObjects):
		//    "Prototype : <ProtoName> { ... };\n};\0" followed by [pos3][quat4][scale].
		ParsePrototypeEntities( data, mapCenter, clipBounds, seen, placements );
	}

	void ParsePrototypeEntities(
		byte[] data,
		Vector3 mapCenter,
		(float minX, float maxX, float minZ, float maxZ)? clipBounds,
		HashSet<(string mesh, int x, int y, int z)> seen,
		List<ObjectPlacement> placements )
	{
		var text = Encoding.ASCII.GetString( data );
		const string protoMarker = "Prototype : ";
		int search = 0;

		while ( true )
		{
			int idx = text.IndexOf( protoMarker, search, StringComparison.Ordinal );
			if ( idx < 0 )
				break;

			int nameStart = idx + protoMarker.Length;
			int brace = text.IndexOf( '{', nameStart );
			if ( brace < 0 || brace - nameStart > 128 )
			{
				search = nameStart;
				continue;
			}

			var protoName = text[nameStart..brace].Trim();

			int depth = 1;
			int p = brace + 1;
			while ( p < text.Length && depth > 0 )
			{
				if ( text[p] == '{' ) depth++;
				else if ( text[p] == '}' ) depth--;
				p++;
			}

			if ( depth != 0 )
			{
				search = brace + 1;
				continue;
			}

			int tOff = p;
			if ( tOff < data.Length && data[tOff] == (byte)';' ) tOff++;
			if ( tOff < data.Length && data[tOff] == 0 ) tOff++;

			search = tOff;
			if ( tOff + 32 > data.Length )
				continue;

			var body = text[brace..p];
			string meshPath = null;
			int msIdx = body.IndexOf( "CoRenderMesh:MeshSet", StringComparison.OrdinalIgnoreCase );
			if ( msIdx >= 0 )
			{
				int at = body.IndexOf( '@', msIdx );
				if ( at > 0 && at - msIdx <= 32 )
				{
					int semi = body.IndexOf( ';', at + 1 );
					if ( semi > at && semi - at <= 256 )
					{
						var candidate = body[(at + 1)..semi].Trim().Replace( '\\', '/' );
						if ( candidate.EndsWith( ".dae", StringComparison.OrdinalIgnoreCase ) )
							candidate = candidate[..^4];
						else if ( candidate.EndsWith( ".mesh", StringComparison.OrdinalIgnoreCase ) )
							candidate = candidate[..^5];

						if ( Host.GetFile( candidate, "Mesh" ) is not null )
							meshPath = candidate;
					}
				}
			}

			meshPath ??= Host.GetPrototypeMesh( protoName );
			if ( meshPath is null )
				continue;

			var position = ReadVec3( data, tOff );
			var rotation = ReadQuat( data, tOff + 12 );
			float scale = BitConverter.ToSingle( data, tOff + 28 );

			if ( TryAddPlacement( meshPath, position, rotation, scale, Vector3.Zero, mapCenter, clipBounds, seen, placements ) )
				search = tOff + 32;
		}
	}

	static bool TryAddPlacement(
		string meshPath,
		Vector3 position,
		Rotation rotation,
		float scale,
		Vector3 baseOffset,
		Vector3 mapCenter,
		(float minX, float maxX, float minZ, float maxZ)? clipBounds,
		HashSet<(string mesh, int x, int y, int z)> seen,
		List<ObjectPlacement> placements )
	{
		float quatLength = rotation.x * rotation.x + rotation.y * rotation.y
			+ rotation.z * rotation.z + rotation.w * rotation.w;

		if ( !float.IsFinite( position.x ) || !float.IsFinite( position.y ) || !float.IsFinite( position.z )
			|| !float.IsFinite( quatLength ) || quatLength < 0.5f || quatLength > 2f
			|| !float.IsFinite( scale ) )
		{
			return false;
		}

		float wx = position.x + baseOffset.x;
		float wy = position.y + baseOffset.y;
		float wz = position.z + baseOffset.z;

		if ( clipBounds is { } cb && (wx < cb.minX || wx > cb.maxX || wz < cb.minZ || wz > cb.maxZ) )
			return true;

		var dedupKey = (meshPath.ToLowerInvariant(), (int)MathF.Round( wx * 2f ), (int)MathF.Round( wy * 2f ), (int)MathF.Round( wz * 2f ));
		if ( !seen.Add( dedupKey ) )
			return true;

		scale = scale <= 0.0001f ? 1f : Math.Clamp( scale, 0.01f, 100f );

		var worldPos = BrutalLegendMount.ConvertPos( new Vector3( wx - mapCenter.x, wy, wz - mapCenter.z ) );
		var worldRot = BrutalLegendMount.ConvertWorldRotation( new Rotation( rotation.x, rotation.y, rotation.z, rotation.w ).Normal );

		placements.Add( new ObjectPlacement( meshPath, worldPos, worldRot, scale ) );
		return true;
	}

	static bool IsMeshPath( string path )
	{
		if ( string.IsNullOrWhiteSpace( path ) || path.Length < 4 || path.Contains( '\0' ) )
			return false;

		foreach ( var prefix in MeshPathPrefixes )
			if ( path.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) )
				return true;

		return false;
	}

	static Vector3 ReadVec3( byte[] data, int offset ) => new(
		BitConverter.ToSingle( data, offset ),
		BitConverter.ToSingle( data, offset + 4 ),
		BitConverter.ToSingle( data, offset + 8 ) );

	static Rotation ReadQuat( byte[] data, int offset ) => new(
		BitConverter.ToSingle( data, offset ),
		BitConverter.ToSingle( data, offset + 4 ),
		BitConverter.ToSingle( data, offset + 8 ),
		BitConverter.ToSingle( data, offset + 12 ) );

	static float SampleHeight( Tile tile, int x, int z )
	{
		x = Math.Clamp( x, 0, HeightfieldSize - 1 );
		z = Math.Clamp( z, 0, HeightfieldSize - 1 );
		return tile.Heights[z * HeightfieldSize + x] / HeightQuantization * tile.Scale.y;
	}

	static string Field( string body, string key )
	{
		foreach ( var part in body.Split( ';' ) )
		{
			int eq = part.IndexOf( '=' );
			if ( eq < 0 )
				continue;

			if ( part[..eq].Trim().Equals( key, StringComparison.OrdinalIgnoreCase ) )
				return part[(eq + 1)..].Trim();
		}

		return null;
	}

	static bool TryParseInt2( string value, out int x, out int y )
	{
		x = 0;
		y = 0;
		if ( string.IsNullOrWhiteSpace( value ) )
			return false;

		value = value.Trim().Trim( '<', '>' );
		var parts = value.Split( ',' );
		if ( parts.Length < 2 )
			return false;

		return int.TryParse( parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out x )
			&& int.TryParse( parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out y );
	}

	static bool TryParseVec3( string value, out Vector3 result )
	{
		result = default;
		if ( string.IsNullOrWhiteSpace( value ) )
			return false;

		value = value.Trim().Trim( '<', '>' );
		var parts = value.Split( ',' );
		if ( parts.Length < 3 )
			return false;

		if ( !float.TryParse( parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x )
			|| !float.TryParse( parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var y )
			|| !float.TryParse( parts[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var z ) )
			return false;

		result = new Vector3( x, y, z );
		return true;
	}

	Material CreateTileTerrainMaterial( Tile tile )
	{
		if ( string.IsNullOrWhiteSpace( tile.RndTilePath ) )
			return CreateFallbackTerrainMaterial();

		var rndEntry = Host.GetFile( tile.RndTilePath, "RndTileData" );
		if ( rndEntry is null )
			return CreateFallbackTerrainMaterial();

		byte[] data;
		try { data = rndEntry.GetData(); }
		catch { return CreateFallbackTerrainMaterial(); }

		if ( data is null || data.Length < 32 )
			return CreateFallbackTerrainMaterial();

		if ( !TryParseRndTileData( data, out var blendPath, out var occPath, out var layerSpecs ) )
			return CreateFallbackTerrainMaterial();

		var blendTex = Host.GetOrLoadTexture( blendPath );
		var occTex = Host.GetOrLoadTexture( occPath );

		// Derive per-tile baked macro texture (<tileDir>/quad_0) when available.
		Texture macroTex = null;
		int lastSlash = tile.RndTilePath.LastIndexOf( '/' );
		if ( lastSlash > 0 )
			macroTex = Host.GetOrLoadTexture( tile.RndTilePath[..lastSlash] + "/quad_0" );

		var layers = new TerrainLayerInfo[4];
		for ( int i = 0; i < 4; i++ )
		{
			layers[i] = i < layerSpecs.Count
				? LoadTerrainLayer( layerSpecs[i].path, layerSpecs[i].tiling )
				: (i > 0 ? layers[0] : new TerrainLayerInfo());
		}

		string matName = "brutal/tile_" + tile.RndTilePath.Replace( '/', '_' ).Replace( '\\', '_' ).ToLowerInvariant();
		try
		{
			var mat = Material.Create( matName, "shaders/brutal_terrain.shader" );
			if ( mat is null )
				return CreateFallbackTerrainMaterial();

			if ( blendTex is not null ) mat.Set( "g_tBlend", blendTex );
			if ( occTex is not null ) mat.Set( "g_tOcclusion", occTex );
			if ( macroTex is not null ) mat.Set( "g_tMacro", macroTex );
			mat.Set( "g_flHasBlend", blendTex is not null ? 1f : 0f );
			mat.Set( "g_flHasOcclusion", occTex is not null ? 1f : 0f );
			mat.Set( "g_flHasMacro", macroTex is not null ? 1f : 0f );

			for ( int i = 0; i < 4; i++ )
			{
				mat.Set( $"g_tLayer{i}", layers[i].Diffuse ?? Texture.White );
				if ( layers[i].Normal is not null )
					mat.Set( $"g_tNormal{i}", layers[i].Normal );
				mat.Set( $"g_vColor{i}", layers[i].Color );
			}

			mat.Set( "g_vLayerTiling", new Vector4( layers[0].Tiling, layers[1].Tiling, layers[2].Tiling, layers[3].Tiling ) );
			mat.Set( "g_vRoughness", new Vector4( layers[0].Roughness, layers[1].Roughness, layers[2].Roughness, layers[3].Roughness ) );
			mat.Set( "g_vNormalScale", new Vector4( layers[0].NormalScale, layers[1].NormalScale, layers[2].NormalScale, layers[3].NormalScale ) );
			mat.Set( "g_vHasNormal", new Vector4(
				layers[0].Normal is not null ? 1f : 0f,
				layers[1].Normal is not null ? 1f : 0f,
				layers[2].Normal is not null ? 1f : 0f,
				layers[3].Normal is not null ? 1f : 0f ) );
			mat.Set( "g_vNormalDxt5", new Vector4(
				layers[0].NormalDxt5 ? 1f : 0f,
				layers[1].NormalDxt5 ? 1f : 0f,
				layers[2].NormalDxt5 ? 1f : 0f,
				layers[3].NormalDxt5 ? 1f : 0f ) );

			return mat;
		}
		catch ( Exception e )
		{
			Log.Warning( $"Tile terrain material create failed {tile.RndTilePath}: {e.Message}" );
			return CreateFallbackTerrainMaterial();
		}
	}

	static bool TryParseRndTileData( byte[] data, out string blendPath, out string occPath, out List<(string path, float tiling)> layers )
	{
		blendPath = null;
		occPath = null;
		layers = [];

		int p = 12;
		if ( !TryReadLenString( data, ref p, out blendPath ) ) return false;
		if ( !TryReadLenString( data, ref p, out occPath ) ) return false;

		// After blend & occlusion paths: int32(1), byte(0), int32(matCount).
		if ( p + 9 > data.Length )
			return true;

		p += 5;
		int matCount = BitConverter.ToInt32( data, p );
		p += 4;
		if ( matCount < 0 || matCount > 64 )
			return true;

		for ( int i = 0; i < matCount && layers.Count < 4; i++ )
		{
			if ( !TryReadLenString( data, ref p, out var matPath ) )
				break;

			float tiling = 12f;
			if ( p + 4 <= data.Length )
			{
				float t = BitConverter.ToSingle( data, p );
				if ( float.IsFinite( t ) && t > 0.5f && t < 512f )
					tiling = t;
			}

			// 16 bytes of material params + 1-byte separator before next entry.
			p += 17;
			layers.Add( (matPath, tiling) );
		}

		return true;
	}

	static bool TryReadLenString( byte[] data, ref int p, out string result )
	{
		result = null;
		if ( p + 4 > data.Length ) return false;
		int len = BitConverter.ToInt32( data, p );
		if ( len < 0 || len > 512 || p + 4 + len > data.Length ) return false;
		p += 4;
		result = Encoding.ASCII.GetString( data, p, len ).TrimEnd( '\0' );
		p += len;
		return true;
	}

	TerrainLayerInfo LoadTerrainLayer( string matPath, float tiling )
	{
		var info = new TerrainLayerInfo { Tiling = Math.Clamp( tiling, 2f, 96f ), Roughness = 0.88f };
		var matEntry = Host.GetFile( matPath, "TerrainMaterial" );
		if ( matEntry is null )
			return info;

		try
		{
			var text = Encoding.ASCII.GetString( matEntry.GetData() );
			var diffRef = BrutalMaterial.ParseRef( text, "DiffuseTexture" );
			var normRef = BrutalMaterial.ParseRef( text, "NormalTexture" );

			info.Diffuse = Host.GetOrLoadTexture( diffRef );
			info.Normal = Host.GetOrLoadTexture( normRef );
			info.NormalDxt5 = BrutalMaterial.IsDxt5( Host, normRef );

			if ( TryParseVec3( BrutalMaterial.ParseRef( text, "DiffuseColor" ), out var col ) )
				info.Color = col;

			if ( float.TryParse( BrutalMaterial.ParseRef( text, "Roughness" ), NumberStyles.Float, CultureInfo.InvariantCulture, out var r ) )
				info.Roughness = Math.Clamp( 0.78f + r * 0.40f, 0.80f, 0.96f );

			if ( float.TryParse( BrutalMaterial.ParseRef( text, "NormalScale" ), NumberStyles.Float, CultureInfo.InvariantCulture, out var ns ) )
				info.NormalScale = Math.Clamp( ns, 0f, 1.25f );
		}
		catch ( Exception e )
		{
			Log.Warning( $"TerrainMaterial load failed {matPath}: {e.Message}" );
		}

		return info;
	}

	Material CreateFallbackTerrainMaterial()
	{
		var texture = FindTerrainTexture();
		string matName = "brutal/terrain_" + entry.FullPath.Replace( '/', '_' ).Replace( '\\', '_' ).ToLowerInvariant();

		try
		{
			var material = Material.Create( matName, "shaders/brutal.shader" );
			if ( material is not null )
			{
				material.Set( "g_tColor", texture ?? Texture.White );
				material.Set( "g_vColorTint", texture is null ? new Vector3( 0.42f, 0.40f, 0.34f ) : Vector3.One );
				material.Set( "g_flRoughness", 0.92f );
				material.Set( "g_flMetalness", 0.0f );
				material.Set( "g_flHasNormal", 0.0f );
				material.Set( "g_flAlphaTest", 0.0f );
				material.Set( "g_flOpacity", 1.0f );
				return material;
			}
		}
		catch ( Exception e )
		{
			Log.Warning( $"Terrain material create failed: {e.Message}" );
		}

		return Material.Load( "materials/dev/reflectivity_30.vmat" );
	}

	Texture FindTerrainTexture()
	{
		var matEntry = Host.GetFilesUnder( "dlc1/terrainmaterials", "TerrainMaterial" ).FirstOrDefault()
			?? Host.GetFilesUnder( "", "TerrainMaterial" ).FirstOrDefault();

		if ( matEntry is null )
			return null;

		try
		{
			var text = Encoding.ASCII.GetString( matEntry.GetData() );
			var textureRef = Field( text, "DiffuseTexture" );
			if ( string.IsNullOrWhiteSpace( textureRef ) || textureRef == "@" )
				return null;

			var textureEntry = Host.GetFile( textureRef.TrimStart( '@' ), "Texture" );
			if ( textureEntry is null )
				return null;

			return BrutalTexture.BuildTexture( textureEntry );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Terrain texture load failed {matEntry.FullPath}: {e.Message}" );
			return null;
		}
	}
}
