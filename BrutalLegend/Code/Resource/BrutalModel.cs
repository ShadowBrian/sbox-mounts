using System;
using System.Runtime.InteropServices;

namespace BrutalLegend;

[StructLayout( LayoutKind.Sequential )]
public struct SkinnedVertex
{
	[VertexLayout.Position]
	public Vector3 position;

	[VertexLayout.Normal]
	public Vector3 normal;

	[VertexLayout.Tangent]
	public Vector3 tangent;

	[VertexLayout.TexCoord]
	public Vector2 texcoord;

	[VertexLayout.BlendIndices]
	public Color32 blendIndices;

	[VertexLayout.BlendWeight]
	public Color32 blendWeights;

	public static readonly VertexAttribute[] Layout =
	[
		new( VertexAttributeType.Position, VertexAttributeFormat.Float32, 3 ),
		new( VertexAttributeType.Normal, VertexAttributeFormat.Float32, 3 ),
		new( VertexAttributeType.Tangent, VertexAttributeFormat.Float32, 3 ),
		new( VertexAttributeType.TexCoord, VertexAttributeFormat.Float32, 2 ),
		new( VertexAttributeType.BlendIndices, VertexAttributeFormat.UInt8, 4 ),
		new( VertexAttributeType.BlendWeights, VertexAttributeFormat.UInt8, 4 )
	];

	public SkinnedVertex( Vector3 pos, Vector3 norm, Vector3 tan, Vector2 uv, Color32 bi, Color32 bw )
	{
		position = pos;
		normal = norm;
		tangent = tan;
		texcoord = uv;
		blendIndices = bi;
		blendWeights = bw;
	}
}

/// <summary>
/// Loads a Brütal Legend <c>Mesh</c> entry and converts it to an s&amp;box <see cref="Model"/>.
/// Folds <c>_lod1.._lod7</c> meshes into the LOD chain, attaches the rig and animations when
/// present, and builds physics collision (ragdolls for biped characters, hulls/meshes for props).
/// </summary>
public sealed partial class BrutalModel( BudhaEntry entry ) : ResourceLoader<BrutalLegendMount>
{
	sealed class Lod0Geometry
	{
		public readonly List<Vector3> AllPositions = [];
		public readonly List<int> AllIndices = [];
		public readonly List<Vector3[]> SubmeshPoints = [];
		public readonly Dictionary<int, List<Vector3>> BoneVertices = [];
		public bool HasSkinnedSubmesh;
	}

	protected override object Load()
	{
		BudhaMesh mesh;
		try
		{
			mesh = BudhaMesh.Parse( entry.GetData() );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Mesh parse failed {entry.FullPath}: {e.Message}" );
			return null;
		}

		if ( mesh.Submeshes.Count == 0 )
			return null;

		// A _lodN mesh is a detail level of its base model and shares that model's rig.
		bool isLod = BudhaEntry.TryGetLodBaseName( entry.FullPath, out string basePath );
		if ( !isLod )
			basePath = entry.FullPath;

		BudhaRig rig = null;
		bool isAccessory = basePath.Contains( "/rig/accessories/", StringComparison.OrdinalIgnoreCase );
		var rigEntry = Host.GetFile( basePath, "Rig" );
		if ( rigEntry is null && isAccessory )
		{
			// Skinned outfit/clothing pieces under <char>/rig/accessories/<part> share <char>/rig/<charName>.
			int accIdx = basePath.IndexOf( "/rig/accessories/", StringComparison.OrdinalIgnoreCase );
			if ( accIdx > 0 )
			{
				var charDir = basePath[..accIdx];
				int lastSlash = charDir.LastIndexOf( '/' );
				var charName = lastSlash >= 0 ? charDir[(lastSlash + 1)..] : charDir;
				rigEntry = Host.GetFile( $"{charDir}/rig/{charName}", "Rig" );
			}
		}
		if ( rigEntry is not null )
		{
			try { rig = BudhaRig.Parse( rigEntry.GetData() ); }
			catch ( Exception ex ) { Log.Warning( $"Rig parse failed {entry.FullPath}: {ex.Message}" ); }
		}

		var builder = Model.Builder.WithName( Path );

		Transform[] boneBindPoses = null;
		if ( rig is not null && rig.Bones.Length > 0 )
		{
			boneBindPoses = new Transform[rig.Bones.Length];
			for ( int bi = 0; bi < rig.Bones.Length; bi++ )
			{
				var bone = rig.Bones[bi];
				var pos = BrutalLegendMount.ConvertPos( bone.Position );
				var rot = BrutalLegendMount.ConvertRotation( bone.Rotation );
				boneBindPoses[bi] = new Transform( pos, rot );

				string parentName = (bone.ParentIndex >= 0 && bone.ParentIndex < rig.Bones.Length)
					? rig.Bones[bone.ParentIndex].Name : null;
				builder.AddBone( bone.Name, pos, rot, parentName );
			}
		}

		var lod0 = new Lod0Geometry();

		int AddSubmeshes( BudhaMesh source, int lod )
		{
			int added = 0;

			foreach ( var sub in source.Submeshes )
			{
				if ( sub.Positions is null || sub.Indices is null || sub.VertCount == 0 )
					continue;

				var resolvedMatName = ResolveMaterialName( source, sub );
				if ( resolvedMatName is null )
					continue;

				try
				{
					var material = Host.GetOrLoadMaterial( resolvedMatName ) ?? Material.Load( "materials/dev/reflectivity_30.vmat" );
					var sboxMesh = new Mesh( material );
					var indices = sub.FaceType == 3 ? ExpandStrip( sub.Indices ) : sub.Indices;
					var pts = new Vector3[sub.VertCount];

					if ( rig is not null && rig.Bones.Length > 0 && sub.IsSkinned && sub.BlendIndices is not null )
					{
						var vertices = new SkinnedVertex[sub.VertCount];
						for ( int i = 0; i < sub.VertCount; i++ )
						{
							byte[] bi = sub.BlendIndices[i];
							byte[] bw = sub.BlendWeights[i];
							int b0 = (bi is not null && bi.Length > 0 && bi[0] < sub.BoneIDS.Length) ? sub.BoneIDS[bi[0]] : 0;
							int b1 = (bi is not null && bi.Length > 1 && bi[1] < sub.BoneIDS.Length) ? sub.BoneIDS[bi[1]] : 0;
							int b2 = (bi is not null && bi.Length > 2 && bi[2] < sub.BoneIDS.Length) ? sub.BoneIDS[bi[2]] : 0;
							int b3 = (bi is not null && bi.Length > 3 && bi[3] < sub.BoneIDS.Length) ? sub.BoneIDS[bi[3]] : 0;

							var weights = NormalizeWeights( bw );
							var pos = BrutalLegendMount.ConvertPos( sub.Positions[i] );
							pts[i] = pos;
							vertices[i] = new SkinnedVertex(
								pos,
								BrutalLegendMount.ConvertDir( sub.Normals[i] ),
								BrutalLegendMount.ConvertDir( sub.Tangents[i] ),
								sub.UVs[i],
								new Color32( (byte)b0, (byte)b1, (byte)b2, (byte)b3 ),
								weights
							);

							if ( lod == 0 )
							{
								int primaryBone = PickPrimaryBone( b0, b1, b2, b3, weights );
								if ( !lod0.BoneVertices.TryGetValue( primaryBone, out var list ) )
									lod0.BoneVertices[primaryBone] = list = [];
								list.Add( pos );
							}
						}

						if ( lod == 0 )
							lod0.HasSkinnedSubmesh = true;

						sboxMesh.CreateVertexBuffer( sub.VertCount, vertices );
						sboxMesh.CreateIndexBuffer( indices.Length, indices );
						sboxMesh.Bounds = BBox.FromPoints( pts );
					}
					else
					{
						var vertices = new SimpleVertex[sub.VertCount];
						for ( int i = 0; i < sub.VertCount; i++ )
						{
							var pos = BrutalLegendMount.ConvertPos( sub.Positions[i] );
							pts[i] = pos;
							vertices[i] = new SimpleVertex(
								pos,
								BrutalLegendMount.ConvertDir( sub.Normals[i] ),
								BrutalLegendMount.ConvertDir( sub.Tangents[i] ),
								sub.UVs[i] );
						}

						sboxMesh.CreateVertexBuffer( sub.VertCount, vertices );
						sboxMesh.CreateIndexBuffer( indices.Length, indices );
						sboxMesh.Bounds = BBox.FromPoints( pts );
					}

					if ( lod == 0 && indices.Length >= 3 )
					{
						int baseVertex = lod0.AllPositions.Count;
						lod0.AllPositions.AddRange( pts );
						for ( int k = 0; k < indices.Length; k++ )
							lod0.AllIndices.Add( baseVertex + indices[k] );
						lod0.SubmeshPoints.Add( pts );
					}

					builder.AddMesh( sboxMesh, lod );
					added++;
				}
				catch ( Exception e )
				{
					Log.Warning( $"Submesh build failed {entry.FullPath}#{sub.MatID}: {e.Message}" );
				}
			}

			return added;
		}

		// Render at full LOD0 detail (2009 Xbox 360 _lod1.._lod7 meshes are very aggressive
		// and unnecessary on modern GPUs; skipping them also speeds up model loading).
		int built = AddSubmeshes( mesh, 0 );

		if ( built == 0 )
			return null;

		if ( !isLod && !isAccessory && rig is not null && rig.Bones.Length > 0 )
			AddAnimations( builder, rig );

		AddPhysics( builder, rig, boneBindPoses, lod0 );

		try
		{
			return builder.Create();
		}
		catch ( Exception e )
		{
			Log.Warning( $"Model.Create failed {entry.FullPath}: {e.Message}" );
			return null;
		}
	}

	void AddAnimations( ModelBuilder builder, BudhaRig rig )
	{
		var path = entry.FullPath.Replace( '\\', '/' );
		int slash = path.LastIndexOf( '/' );
		if ( slash < 0 ) return;

		var dir = path[..slash];
		var prefixes = new List<string> { dir + "/animations/" };

		int parentSlash = dir.LastIndexOf( '/' );
		if ( parentSlash >= 0 )
			prefixes.Add( dir[..parentSlash] + "/animations/" );

		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

		foreach ( var prefix in prefixes )
		{
			foreach ( var animEntry in Host.GetFilesUnder( prefix, "AnimResource" ) )
			{
				if ( !seen.Add( animEntry.FullPath ) )
					continue;

				BudhaAnimation data;
				try
				{
					data = BudhaAnimation.Parse( animEntry.GetData(), System.IO.Path.GetFileName( animEntry.FullPath ) );
				}
				catch ( Exception e )
				{
					Log.Warning( $"Anim parse failed {animEntry.FullPath}: {e.Message}" );
					continue;
				}

				if ( data is null || data.MaxBoneIndex < 0 || data.MaxBoneIndex >= rig.Bones.Length )
					continue;

				try
				{
					data.AppendTo( builder, rig, BrutalLegendMount.ConvertPos, BrutalLegendMount.ConvertRotation );
				}
				catch ( Exception e )
				{
					Log.Warning( $"Anim build failed {animEntry.FullPath}: {e.Message}" );
				}
			}
		}
	}

	/// <summary>
	/// Resolves a submesh's material name. <c>nomaterial</c> is a placeholder in the exporter;
	/// inside a character mesh it is a missing hair card, so reuse the hair-sheet material.
	/// </summary>
	static string ResolveMaterialName( BudhaMesh source, BudhaSubmesh sub )
	{
		var name = (sub.MatID >= 0 && sub.MatID < source.Materials.Length) ? source.Materials[sub.MatID] : null;
		if ( string.IsNullOrEmpty( name ) || !name.Contains( "nomaterial", StringComparison.OrdinalIgnoreCase ) )
			return name;

		string sheet = null, hair = null;
		foreach ( var m in source.Materials )
		{
			if ( sheet is null && m.Contains( "hairsheet", StringComparison.OrdinalIgnoreCase ) ) sheet = m;
			if ( hair is null && m.EndsWith( "/hair", StringComparison.OrdinalIgnoreCase ) ) hair = m;
		}

		return sheet ?? hair;
	}

	static int PickPrimaryBone( int b0, int b1, int b2, int b3, Color32 w )
	{
		int best = b0;
		byte bestW = w.r;
		if ( w.g > bestW ) { best = b1; bestW = w.g; }
		if ( w.b > bestW ) { best = b2; bestW = w.b; }
		if ( w.a > bestW ) { best = b3; }
		return best;
	}

	static Color32 NormalizeWeights( byte[] w )
	{
		if ( w is null || w.Length < 4 ) return new Color32( 255, 0, 0, 0 );
		int sum = w[0] + w[1] + w[2] + w[3];
		if ( sum == 0 ) return new Color32( 255, 0, 0, 0 );
		if ( sum == 255 ) return new Color32( w[0], w[1], w[2], w[3] );
		int w0 = (w[0] * 255 + (sum / 2)) / sum;
		int w1 = (w[1] * 255 + (sum / 2)) / sum;
		int w2 = (w[2] * 255 + (sum / 2)) / sum;
		int w3 = (w[3] * 255 + (sum / 2)) / sum;
		w0 += 255 - (w0 + w1 + w2 + w3);
		return new Color32(
			(byte)Math.Clamp( w0, 0, 255 ),
			(byte)Math.Clamp( w1, 0, 255 ),
			(byte)Math.Clamp( w2, 0, 255 ),
			(byte)Math.Clamp( w3, 0, 255 ) );
	}

	/// <summary>Expands a triangle-strip index buffer into a triangle list with consistent winding.</summary>
	static int[] ExpandStrip( int[] s )
	{
		if ( s.Length < 3 ) return Array.Empty<int>();
		var list = new List<int>();
		for ( int k = 0; k + 2 < s.Length; k++ )
		{
			int a = s[k], b = s[k + 1], c = s[k + 2];
			if ( a == b || b == c || a == c ) continue;
			if ( (k & 1) == 0 ) { list.Add( a ); list.Add( b ); list.Add( c ); }
			else { list.Add( b ); list.Add( a ); list.Add( c ); }
		}
		return list.ToArray();
	}
}
