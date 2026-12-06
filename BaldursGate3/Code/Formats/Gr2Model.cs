using System;
using System.Collections.Generic;

namespace BaldursGate3.Formats;

/// <summary>Builds an s&amp;box model from the first model in a GR2 file.</summary>
internal static class Gr2Model
{
	/// <summary>Granny files carry metres; s&amp;box units are inches.</summary>
	const float UnitScale = 39.37f;

	/// <summary>Granny is Y up with X right; s&amp;box is Z up with X forward.</summary>
	static readonly Rotation Basis = new( 0.5f, 0.5f, 0.5f, 0.5f );

	public static Model Build( byte[] data, string name, Func<string, int, Material> resolveMaterial = null, IEnumerable<(string Name, Gr2Animation Clip, bool Looping)> animations = null, Vector3? alignHeadTo = null )
	{
		var file = Gr2File.Open( data );
		var builder = new ModelBuilder().WithName( name );

		var skeleton = ReadSkeleton( file );
		if ( alignHeadTo.HasValue && skeleton.NameToIndex.TryGetValue( "Head_M", out var headIdx ) )
		{
			var delta = alignHeadTo.Value - skeleton.Bones[headIdx].WorldTransform.Position;
			if ( delta.LengthSquared > 0.04f )
			{
				// Universal BG3 hair meshes author vertices at the character's true world head height
				// while placing their Head_M bind bone at the skull center (~3.5" higher than body Head_M).
				// Shifting only the bind skeleton to match body Head_M preserves the vertices' true crown height on BoneMerge.
				for ( var i = 0; i < skeleton.Bones.Length; i++ )
				{
					var b = skeleton.Bones[i];
					skeleton.Bones[i] = b with { WorldTransform = new Transform( b.WorldTransform.Position + delta, b.WorldTransform.Rotation, b.WorldTransform.Scale ) };
				}
			}
		}

		resolveMaterial ??= ( _, _ ) => CreateMaterial( name );

		var result = AddMeshes( file, builder, name, resolveMaterial, skeleton );
		if ( !result.Added )
			return null;

		if ( skeleton.Bones.Length > 0 )
		{
			var modelBones = new ModelBuilder.Bone[skeleton.Bones.Length];
			for ( var i = 0; i < skeleton.Bones.Length; i++ )
			{
				var b = skeleton.Bones[i];
				modelBones[i] = new ModelBuilder.Bone( b.Name, b.ParentName, b.WorldTransform.Position, b.WorldTransform.Rotation )
				{
					Bounds = result.BoneBounds[i]
				};
			}
			builder.AddBones( modelBones );

			if ( animations is not null )
			{
				var bindPose = new (string Name, Transform LocalBindPose)[skeleton.Bones.Length];
				for ( var i = 0; i < skeleton.Bones.Length; i++ )
					bindPose[i] = (skeleton.Bones[i].Name, skeleton.Bones[i].LocalTransform);

				var usedNames = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
				foreach ( var (clipName, clip, looping) in animations )
				{
					if ( clip is null || string.IsNullOrWhiteSpace( clipName ) || !usedNames.Add( clipName ) )
						continue;

					var frames = clip.SampleFrames( bindPose );
					var anim = builder.AddAnimation( clipName, clip.FrameRate ).WithLooping( looping );
					for ( var f = 0; f < frames.Length; f++ )
						anim.AddFrame( frames[f] );
				}
			}
		}

		if ( result.HasBounds )
		{
			builder.WithViewBounds( result.TotalBounds );
			builder.WithHullBounds( result.TotalBounds );
		}

		return builder.Create();
	}

	readonly record struct SkeletonBone( string Name, string ParentName, Transform LocalTransform, Transform WorldTransform );

	readonly record struct SkeletonData( SkeletonBone[] Bones, Dictionary<string, int> NameToIndex );

	static SkeletonData ReadSkeleton( Gr2File file )
	{
		var boneNameToIndex = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );

		if ( !file.TryFind( file.RootType, "Skeletons", out var skeletons, out var skeletonsOffset ) )
			return new SkeletonData( [], boneNameToIndex );

		var (skeletonArray, skeletonCount) = file.ReadArray( file.RootObject + skeletonsOffset );
		if ( skeletonCount == 0 )
			return new SkeletonData( [], boneNameToIndex );

		var skeleton = file.ReadPointer( skeletonArray );

		if ( !file.TryFind( skeletons.Children, "Bones", out var bones, out var bonesOffset ) )
			return new SkeletonData( [], boneNameToIndex );

		var (boneArray, boneCount) = file.ReadArray( skeleton + bonesOffset );
		var stride = file.ListSize( bones.Children );
		var names = new string[boneCount];

		for ( var i = 0; i < boneCount; i++ )
		{
			var at = boneArray + i * stride;
			names[i] = file.ReadString( file.ReadPointer( at ) );
			boneNameToIndex.TryAdd( names[i], i );
		}

		var worldTransforms = new Transform[boneCount];
		var result = new SkeletonBone[boneCount];

		for ( var i = 0; i < boneCount; i++ )
		{
			var at = boneArray + i * stride;
			var parent = file.ReadInt( at + 8 );
			var transform = at + 12;
			var flags = file.ReadInt( transform );

			// A component whose flag is clear is the identity, whatever bytes sit in its slot.
			var position = ( flags & 1 ) != 0 ? ToBox( ReadVector3( file, transform + 4 ) * UnitScale ) : Vector3.Zero;
			var rotation = ( flags & 2 ) != 0
				? new Rotation(
					file.ReadFloat( transform + 16 ),
					file.ReadFloat( transform + 20 ),
					file.ReadFloat( transform + 24 ),
					file.ReadFloat( transform + 28 ) )
				: Rotation.Identity;

			if ( !float.IsFinite( position.x ) || !float.IsFinite( position.y ) || !float.IsFinite( position.z ) )
				position = Vector3.Zero;

			var length = rotation.x * rotation.x + rotation.y * rotation.y + rotation.z * rotation.z + rotation.w * rotation.w;
			if ( !float.IsFinite( length ) || length < 1e-8f )
				rotation = Rotation.Identity;

			var local = new Transform( position, Basis * rotation * Basis.Inverse );
			var validParent = parent >= 0 && parent < i;
			var world = validParent ? worldTransforms[parent].ToWorld( local ) : local;
			worldTransforms[i] = world;

			result[i] = new SkeletonBone( names[i], validParent ? names[parent] : null, local, world );
		}

		return new SkeletonData( result, boneNameToIndex );
	}

	readonly record struct MeshBuildResult( bool Added, bool HasBounds, BBox TotalBounds, BBox?[] BoneBounds );

	static MeshBuildResult AddMeshes( Gr2File file, ModelBuilder builder, string name, Func<string, int, Material> resolveMaterial, SkeletonData skeleton )
	{
		var empty = new MeshBuildResult( false, false, default, [] );

		if ( !file.TryFind( file.RootType, "Models", out var models, out var modelsOffset ) )
			return empty;

		var (modelArray, modelCount) = file.ReadArray( file.RootObject + modelsOffset );
		if ( modelCount == 0 )
			return empty;

		var model = file.ReadPointer( modelArray );

		if ( !file.TryFind( models.Children, "MeshBindings", out var bindings, out var bindingsOffset ) )
			return empty;

		var (bindingArray, bindingCount) = file.ReadArray( model + bindingsOffset );
		if ( bindingCount == 0 )
			return empty;

		var bindingStride = file.ListSize( bindings.Children );
		if ( !file.TryFind( bindings.Children, "Mesh", out _, out var meshOffset ) )
			return empty;

		file.TryFind( file.RootType, "Meshes", out var meshes, out _ );
		file.TryFind( file.RootType, "VertexDatas", out var vertexDatas, out _ );
		file.TryFind( file.RootType, "TriTopologies", out var topologies, out _ );

		var bound = new List<(int Mesh, string MeshName, int Lod, int Index)>();
		for ( var i = 0; i < bindingCount; i++ )
		{
			var mesh = file.ReadPointer( bindingArray + i * bindingStride + meshOffset );
			if ( mesh != 0 )
			{
				var meshName = ReadMeshName( file, meshes.Children, mesh );
				bound.Add( (mesh, meshName, ParseLod( meshName ), i) );
			}
		}

		if ( bound.Count == 0 )
			return empty;

		// Every LOD of a model is bound; only the closest one belongs in the s&box model.
		var lowest = bound.Min( entry => entry.Lod );
		var lodMeshes = bound.Where( entry => entry.Lod == lowest ).ToList();

		// Filter out invisible cloth simulation proxies, tearlines, and shadow/occluder proxies when real meshes exist.
		var visible = lodMeshes.Where( entry => !IsProxyMeshName( entry.MeshName ) ).ToList();
		if ( visible.Count > 0 )
			lodMeshes = visible;

		var added = false;
		var hasBounds = false;
		BBox totalBounds = default;
		var boneBounds = new BBox?[skeleton.Bones.Length];

		foreach ( var (mesh, meshName, _, index) in lodMeshes )
		{
			var material = resolveMaterial( meshName, index ) ?? CreateMaterial( name );
			if ( lodMeshes.Count > 1 && ( material.Name.Contains( "Engine_Default_Mesh_Lit_Opaque", StringComparison.OrdinalIgnoreCase )
				|| material.Name.Contains( "SHARED_InvisibleMat", StringComparison.OrdinalIgnoreCase ) ) )
				continue;

			if ( AddMesh( file, builder, meshes.Children, vertexDatas.Children, topologies.Children, mesh, string.IsNullOrEmpty( meshName ) ? name : meshName, material, skeleton, boneBounds, out var meshBounds ) )
			{
				added = true;
				totalBounds = hasBounds ? totalBounds.AddBBox( meshBounds ) : meshBounds;
				hasBounds = true;
			}
		}

		return new MeshBuildResult( added, hasBounds, totalBounds, boneBounds );
	}

	static bool IsProxyMeshName( string meshName )
	{
		if ( string.IsNullOrEmpty( meshName ) )
			return false;

		return meshName.EndsWith( "_Cloth", StringComparison.OrdinalIgnoreCase )
			|| meshName.Contains( "_Cloth_Mesh", StringComparison.OrdinalIgnoreCase )
			|| meshName.Contains( "_Tearline_", StringComparison.OrdinalIgnoreCase )
			|| meshName.Contains( "_Eyeshadow_", StringComparison.OrdinalIgnoreCase )
			|| meshName.Contains( "_Proxy", StringComparison.OrdinalIgnoreCase )
			|| meshName.Contains( "_Occluder", StringComparison.OrdinalIgnoreCase )
			|| meshName.EndsWith( "_Shadow", StringComparison.OrdinalIgnoreCase );
	}

	static string ReadMeshName( Gr2File file, int meshType, int mesh )
	{
		if ( !file.TryFind( meshType, "Name", out _, out var nameOffset ) )
			return string.Empty;

		var ptr = file.ReadPointer( mesh + nameOffset );
		return ptr == 0 ? string.Empty : file.ReadString( ptr );
	}

	/// <summary>Reads the LOD number from a mesh name ("..._Mesh_LOD2"), or zero when it has none.</summary>
	static int ParseLod( string name )
	{
		if ( string.IsNullOrEmpty( name ) )
			return 0;

		var index = name.LastIndexOf( "LOD", StringComparison.OrdinalIgnoreCase );
		if ( index < 0 )
			return 0;

		return int.TryParse( name[( index + 3 )..], out var lod ) ? lod : 0;
	}

	/// <summary>A plain clay material, used when a caller has no maps to give.</summary>
	static Material CreateMaterial( string name ) => Material.Create( $"{name}.vmat", "shaders/bg3.shader" );

	static bool AddMesh( Gr2File file, ModelBuilder builder, int meshType, int vertexDataType, int topologyType, int mesh, string name, Material material, SkeletonData skeleton, BBox?[] boneBounds, out BBox bounds )
	{
		bounds = default;

		if ( !file.TryFind( meshType, "PrimaryVertexData", out _, out var vertexOffset ) )
			return false;

		if ( !file.TryFind( meshType, "PrimaryTopology", out _, out var topologyOffset ) )
			return false;

		var vertexData = file.ReadPointer( mesh + vertexOffset );
		var topology = file.ReadPointer( mesh + topologyOffset );
		if ( vertexData == 0 || topology == 0 )
			return false;

		var boneMap = ReadBoneMap( file, meshType, mesh, skeleton.NameToIndex );
		var captureBodyCuts = name.Contains( "_NKD_Body", StringComparison.OrdinalIgnoreCase );
		var vertices = ReadVertices( file, vertexDataType, vertexData, boneMap, captureBodyCuts, out var vertCutMask );
		if ( vertices.Count == 0 )
			return false;

		var indices = ReadIndices( file, topologyType, topology );
		if ( indices.Count == 0 )
			return false;

		var data = vertices.ToArray();
		Sanitise( data, indices, skeleton.Bones.Length );
		if ( indices.Count < 3 )
			return false;

		ComputeNormals( data, indices );
		bounds = BBox.FromPoints( data.Select( v => v.Position ).ToArray() );

		// Accumulate bone-local bounding boxes so skinned models never frustum-cull prematurely.
		if ( skeleton.Bones.Length > 0 )
		{
			for ( var i = 0; i < data.Length; i++ )
			{
				var v = data[i];
				AddBoneBound( skeleton, boneBounds, v.BlendIndices.r, v.BlendWeights.r, v.Position );
				AddBoneBound( skeleton, boneBounds, v.BlendIndices.g, v.BlendWeights.g, v.Position );
				AddBoneBound( skeleton, boneBounds, v.BlendIndices.b, v.BlendWeights.b, v.Position );
				AddBoneBound( skeleton, boneBounds, v.BlendIndices.a, v.BlendWeights.a, v.Position );
			}
		}

		if ( vertCutMask is not null && TryAddBodyGroupMeshes( builder, name, material, data, indices, vertCutMask ) )
			return true;

		var result = new Mesh( name, material, MeshPrimitiveType.Triangles );
		result.CreateVertexBuffer( data.Length, data );
		result.CreateIndexBuffer( indices.Count, indices );
		result.Bounds = bounds;
		builder.AddMesh( result );

		return true;
	}

	/// <summary>
	/// Splits a BG3 humanoid body mesh into native s&amp;box bodygroups using Larian's <c>DiffuseColor0.G</c>
	/// vertex-cut region IDs so covered torso/arms/legs/feet can be hidden cleanly via <c>SetBodyGroup</c>
	/// (choice 0 = visible, choice 1 = hidden) without shader discard or armor clipping.
	/// </summary>
	static bool TryAddBodyGroupMeshes( ModelBuilder builder, string baseName, Material material, Bg3Vertex[] data, List<int> indices, byte[] vertCutMask )
	{
		static string MapBodyGroup( byte g )
		{
			if ( Math.Abs( g - 50 ) <= 4 ) return "Torso";
			if ( Math.Abs( g - 30 ) <= 4 ) return "Shoulders";
			if ( Math.Abs( g - 65 ) <= 4 ) return "UpperArms";
			if ( Math.Abs( g - 80 ) <= 4 || Math.Abs( g - 58 ) <= 4 ) return "Forearms";
			if ( Math.Abs( g - 95 ) <= 4 ) return "Hands";
			if ( Math.Abs( g - 185 ) <= 6 ) return "Legs";
			if ( Math.Abs( g - 15 ) <= 4 || Math.Abs( g - 36 ) <= 4 ) return "Calves";
			if ( Math.Abs( g - 150 ) <= 6 ) return "Feet";
			return null; // Neck (110/130) and unmasked base geometry stay always visible.
		}

		var baseTris = new List<int>();
		var groupTris = new Dictionary<string, List<int>>( StringComparer.Ordinal );

		for ( var i = 0; i + 2 < indices.Count; i += 3 )
		{
			int i0 = indices[i], i1 = indices[i + 1], i2 = indices[i + 2];
			var g0 = MapBodyGroup( vertCutMask[i0] );
			var g1 = MapBodyGroup( vertCutMask[i1] );
			var g2 = MapBodyGroup( vertCutMask[i2] );

			// Majority vote among hideable groups, falling back to any hideable vertex so seam triangles hide cleanly under armor.
			string group = null;
			if ( g0 is not null && ( g0 == g1 || g0 == g2 ) ) group = g0;
			else if ( g1 is not null && g1 == g2 ) group = g1;
			else group = g0 ?? g1 ?? g2;

			if ( group is null )
			{
				baseTris.Add( i0 );
				baseTris.Add( i1 );
				baseTris.Add( i2 );
			}
			else
			{
				if ( !groupTris.TryGetValue( group, out var list ) )
					groupTris[group] = list = [];
				list.Add( i0 );
				list.Add( i1 );
				list.Add( i2 );
			}
		}

		// Only emit bodygroups if the mesh actually contains multiple distinct BG3 cut regions.
		if ( groupTris.Count < 2 )
			return false;

		static Mesh BuildSubMesh( string meshName, Material mat, Bg3Vertex[] allVerts, List<int> triIndices )
		{
			var remap = new Dictionary<int, int>( triIndices.Count / 2 );
			var subVerts = new List<Bg3Vertex>( triIndices.Count / 2 );
			var subIndices = new List<int>( triIndices.Count );

			for ( var i = 0; i < triIndices.Count; i++ )
			{
				var orig = triIndices[i];
				if ( !remap.TryGetValue( orig, out var idx ) )
				{
					idx = subVerts.Count;
					remap[orig] = idx;
					subVerts.Add( allVerts[orig] );
				}
				subIndices.Add( idx );
			}

			var subArr = subVerts.ToArray();
			var subMesh = new Mesh( meshName, mat, MeshPrimitiveType.Triangles );
			subMesh.CreateVertexBuffer( subArr.Length, subArr );
			subMesh.CreateIndexBuffer( subIndices.Count, subIndices );
			subMesh.Bounds = BBox.FromPoints( subArr.Select( v => v.Position ).ToArray() );
			return subMesh;
		}

		if ( baseTris.Count >= 3 )
			builder.AddMesh( BuildSubMesh( $"{baseName}_Neck", material, data, baseTris ), "Neck", 0 );

		string[] orderedGroups = ["Torso", "Shoulders", "UpperArms", "Forearms", "Hands", "Legs", "Calves", "Feet"];
		foreach ( var groupName in orderedGroups )
		{
			if ( !groupTris.TryGetValue( groupName, out var tris ) || tris.Count < 3 )
				continue;

			builder.AddMesh( BuildSubMesh( $"{baseName}_{groupName}", material, data, tris ), groupName, 0 );
			builder.AddMesh( (Mesh)null, groupName, 1 );
		}

		return true;
	}

	static void AddBoneBound( SkeletonData skeleton, BBox?[] boneBounds, byte boneIndex, byte weight, Vector3 modelPos )
	{
		if ( weight == 0 || boneIndex >= skeleton.Bones.Length )
			return;

		var localPos = skeleton.Bones[boneIndex].WorldTransform.PointToLocal( modelPos );
		boneBounds[boneIndex] = boneBounds[boneIndex] is { } existing
			? existing.AddPoint( localPos )
			: new BBox( localPos, localPos );
	}

	/// <summary>Maps a mesh's local BoneBindings indices to global skeleton bone indices.</summary>
	static byte[] ReadBoneMap( Gr2File file, int meshType, int mesh, Dictionary<string, int> boneNameToIndex )
	{
		if ( boneNameToIndex.Count == 0 )
			return null;

		if ( !file.TryFind( meshType, "BoneBindings", out var bindings, out var bindingsOffset ) )
			return null;

		var (array, count) = file.ReadArray( mesh + bindingsOffset );
		if ( count <= 0 || array == 0 )
			return null;

		var stride = file.ListSize( bindings.Children );
		var map = new byte[count];

		for ( var i = 0; i < count; i++ )
		{
			var namePtr = file.ReadPointer( array + i * stride );
			var boneName = namePtr != 0 ? file.ReadString( namePtr ) : string.Empty;
			map[i] = boneNameToIndex.TryGetValue( boneName, out var globalIdx ) && globalIdx < 256
				? (byte)globalIdx
				: (byte)0;
		}

		return map;
	}

	static List<Bg3Vertex> ReadVertices( Gr2File file, int vertexDataType, int vertexData, byte[] boneMap, bool captureBodyCuts, out byte[] vertCutMask )
	{
		vertCutMask = null;
		var result = new List<Bg3Vertex>();

		if ( !file.TryFind( vertexDataType, "Vertices", out _, out var offset ) )
			return result;

		var field = vertexData + offset;
		var type = file.ReadPointer( field );
		var count = file.ReadInt( field + 8 );
		var data = file.ReadPointer( field + 12 );

		if ( type == 0 || count <= 0 || data == 0 )
			return result;

		var stride = file.ListSize( type );
		var components = new Dictionary<string, (int Offset, int Kind)>( StringComparer.OrdinalIgnoreCase );
		var position = 0;

		foreach ( var member in file.ReadMembers( type ) )
		{
			components[file.ReadName( member.NameAddress )] = (position, member.Kind);
			position += file.MemberSize( member );
		}

		if ( !components.TryGetValue( "Position", out var posComp ) )
			return result;

		var hasUv = components.TryGetValue( "TextureCoordinates0", out var uvComp );
		var hasUv1 = components.TryGetValue( "TextureCoordinates1", out var uv1Comp );
		var hasQTangent = components.TryGetValue( "QTangent", out var tangentComp );
		var hasNormal = components.TryGetValue( "Normal", out var normalComp );
		var hasWeights = components.TryGetValue( "BoneWeights", out var weightsComp );
		var hasIndices = components.TryGetValue( "BoneIndices", out var indicesComp );
		var hasColor0 = components.TryGetValue( "DiffuseColor0", out var color0Comp ) && captureBodyCuts;
		if ( hasColor0 )
			vertCutMask = new byte[count];

		result.Capacity = count;
		for ( var i = 0; i < count; i++ )
		{
			var at = data + i * stride;
			if ( hasColor0 )
				vertCutMask[i] = file.ReadByte( at + color0Comp.Offset + 1 );

			var p = ReadVector3( file, at + posComp.Offset ) * UnitScale;

			Vector3 normal = Vector3.Zero;
			Vector4 tangent = new( Vector3.Right, 1 );
			if ( hasQTangent )
			{
				var frame = ReadFrame( file, at + tangentComp.Offset );
				normal = ToBox( frame.Normal );
				tangent = new Vector4( ToBox( frame.Tangent ), frame.Handedness );
			}
			else if ( hasNormal && normalComp.Kind == Gr2File.MemberKind.Real32 )
			{
				normal = ToBox( ReadVector3( file, at + normalComp.Offset ) );
			}

			Vector2 uv = Vector2.Zero;
			if ( hasUv )
			{
				uv = uvComp.Kind == Gr2File.MemberKind.Real32
					? new Vector2( file.ReadFloat( at + uvComp.Offset ), file.ReadFloat( at + uvComp.Offset + 4 ) )
					: new Vector2( file.ReadHalf( at + uvComp.Offset ), file.ReadHalf( at + uvComp.Offset + 2 ) );
			}

			Vector2 uv1 = uv;
			if ( hasUv1 )
			{
				uv1 = uv1Comp.Kind == Gr2File.MemberKind.Real32
					? new Vector2( file.ReadFloat( at + uv1Comp.Offset ), file.ReadFloat( at + uv1Comp.Offset + 4 ) )
					: new Vector2( file.ReadHalf( at + uv1Comp.Offset ), file.ReadHalf( at + uv1Comp.Offset + 2 ) );
			}

			Color32 blendIndices = default;
			Color32 blendWeights = default;
			if ( hasIndices && hasWeights )
			{
				var b0 = file.ReadByte( at + indicesComp.Offset );
				var b1 = file.ReadByte( at + indicesComp.Offset + 1 );
				var b2 = file.ReadByte( at + indicesComp.Offset + 2 );
				var b3 = file.ReadByte( at + indicesComp.Offset + 3 );

				if ( boneMap is not null )
				{
					b0 = b0 < boneMap.Length ? boneMap[b0] : (byte)0;
					b1 = b1 < boneMap.Length ? boneMap[b1] : (byte)0;
					b2 = b2 < boneMap.Length ? boneMap[b2] : (byte)0;
					b3 = b3 < boneMap.Length ? boneMap[b3] : (byte)0;
				}

				blendIndices = new Color32( b0, b1, b2, b3 );
				blendWeights = new Color32(
					file.ReadByte( at + weightsComp.Offset ),
					file.ReadByte( at + weightsComp.Offset + 1 ),
					file.ReadByte( at + weightsComp.Offset + 2 ),
					file.ReadByte( at + weightsComp.Offset + 3 ) );
			}
			else if ( boneMap is { Length: > 0 } )
			{
				// Rigidly-bound single-bone meshes (ears, horns, circlets, helmets) omit per-vertex skinning streams.
				blendIndices = new Color32( boneMap[0], 0, 0, 0 );
				blendWeights = new Color32( 255, 0, 0, 0 );
			}

			result.Add( new Bg3Vertex
			{
				Position = ToBox( p ),
				Normal = normal,
				Tangent = tangent,
				TexCoord = uv,
				TexCoord1 = uv1,
				BlendIndices = blendIndices,
				BlendWeights = blendWeights
			} );
		}

		return result;
	}

	static List<int> ReadIndices( Gr2File file, int type, int topology )
	{
		var result = new List<int>();
		var offset = 0;
		var indices16 = -1;
		var indices32 = -1;

		foreach ( var member in file.ReadMembers( type ) )
		{
			var name = file.ReadName( member.NameAddress );
			if ( name == "Indices" )
				indices32 = offset;
			else if ( name == "Indices16" )
				indices16 = offset;

			offset += file.MemberSize( member );
		}

		if ( indices16 >= 0 )
		{
			var (array, count) = file.ReadArray( topology + indices16 );
			if ( count > 0 )
			{
				result.Capacity = count;
				for ( var i = 0; i < count; i++ )
					result.Add( file.ReadUShort( array + i * 2 ) );

				return result;
			}
		}

		if ( indices32 >= 0 )
		{
			var (array, count) = file.ReadArray( topology + indices32 );
			if ( count > 0 )
			{
				result.Capacity = count;
				for ( var i = 0; i < count; i++ )
					result.Add( file.ReadInt( array + i * 4 ) );
			}
		}

		return result;
	}

	/// <summary>
	/// Drops triangles that point outside the vertex buffer and keeps only finite positions; a
	/// single bad index is enough to take the renderer down.
	/// </summary>
	static void Sanitise( Bg3Vertex[] vertices, List<int> indices, int boneCount )
	{
		var maxBone = (byte)Math.Max( 0, boneCount - 1 );

		for ( var i = 0; i < vertices.Length; i++ )
		{
			var p = vertices[i].Position;
			if ( !float.IsFinite( p.x ) || !float.IsFinite( p.y ) || !float.IsFinite( p.z ) )
				vertices[i].Position = Vector3.Zero;

			// Bone indices must stay inside the skeleton the renderer was given.
			var blend = vertices[i].BlendIndices;
			vertices[i].BlendIndices = new Color32(
				Math.Min( blend.r, maxBone ),
				Math.Min( blend.g, maxBone ),
				Math.Min( blend.b, maxBone ),
				Math.Min( blend.a, maxBone ) );
		}

		var kept = new List<int>( indices.Count / 3 * 3 );
		for ( var i = 0; i + 2 < indices.Count; i += 3 )
		{
			var a = indices[i];
			var b = indices[i + 1];
			var c = indices[i + 2];

			if ( (uint)a >= vertices.Length || (uint)b >= vertices.Length || (uint)c >= vertices.Length )
				continue;

			kept.Add( a );
			kept.Add( b );
			kept.Add( c );
		}

		indices.Clear();
		indices.AddRange( kept );
	}

	/// <summary>
	/// Accumulates face normals per vertex. Granny's QTangent packs the normal and tangent into a
	/// quaternion whose handedness varies between exporters; triangle geometry is the safe source.
	/// </summary>
	static void ComputeNormals( Bg3Vertex[] vertices, List<int> indices )
	{
		var accumulated = new Vector3[vertices.Length];

		for ( var i = 0; i + 2 < indices.Count; i += 3 )
		{
			var a = indices[i];
			var b = indices[i + 1];
			var c = indices[i + 2];
			if ( (uint)a >= vertices.Length || (uint)b >= vertices.Length || (uint)c >= vertices.Length )
				continue;

			var normal = Vector3.Cross( vertices[b].Position - vertices[a].Position, vertices[c].Position - vertices[a].Position );
			accumulated[a] += normal;
			accumulated[b] += normal;
			accumulated[c] += normal;
		}

		for ( var i = 0; i < vertices.Length; i++ )
		{
			var normal = vertices[i].Normal;

			if ( normal.LengthSquared > 1e-6f )
			{
				vertices[i].Normal = normal.Normal;
				continue;
			}

			// No authored normal: the winding is reversed in this format, so flip the face normal.
			vertices[i].Normal = accumulated[i].LengthSquared > 1e-12f ? -accumulated[i].Normal : Vector3.Up;
			vertices[i].Tangent = new Vector4( Vector3.Right, 1 );
		}
	}

	/// <summary>
	/// Decodes a Crytek/Larian QTangent: quaternion axes are (tangent, bitangent, normal) and
	/// <c>w &lt; 0</c> encodes a reflection that flips both the normal and bitangent handedness.
	/// </summary>
	static (Vector3 Normal, Vector3 Tangent, float Handedness) ReadFrame( Gr2File file, int address )
	{
		var qx = file.ReadShort( address ) / 32767f;
		var qy = file.ReadShort( address + 2 ) / 32767f;
		var qz = file.ReadShort( address + 4 ) / 32767f;
		var qw = file.ReadShort( address + 6 ) / 32767f;

		var reflection = qw < 0f ? -1f : 1f;
		var rotation = new Rotation( qx, qy, qz, qw );

		var axisX = rotation * new Vector3( 1, 0, 0 );
		var axisZ = rotation * new Vector3( 0, 0, 1 );

		return (axisZ * reflection, axisX, reflection);
	}

	/// <summary>Granny (X right, Y up, Z forward) to s&amp;box (X forward, Y left, Z up).</summary>
	static Vector3 ToBox( Vector3 value ) => new( value.z, value.x, value.y );

	static Vector3 ReadVector3( Gr2File file, int address ) =>
		new( file.ReadFloat( address ), file.ReadFloat( address + 4 ), file.ReadFloat( address + 8 ) );
}

/// <summary>A Granny vertex with skinned attributes for the s&amp;box renderer.</summary>
public struct Bg3Vertex
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.Tangent] public Vector4 Tangent;
	[VertexLayout.TexCoord] public Vector2 TexCoord;
	[VertexLayout.TexCoord( 1 )] public Vector2 TexCoord1;
	[VertexLayout.BlendIndices] public Color32 BlendIndices;
	[VertexLayout.BlendWeight] public Color32 BlendWeights;
}
