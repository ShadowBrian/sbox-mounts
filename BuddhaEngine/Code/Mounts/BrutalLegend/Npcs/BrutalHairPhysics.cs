using System;

namespace BuddhaEngine.BrutalLegend;

/// <summary>
/// Lightweight Verlet hair-chain solver for Brütal Legend characters with multi-segment hair rigs
/// (Eddie, Ophelia, Lita, Lars, Headbanger, Lionwhyte, Ozzy, Kill Master, Frightwig, etc.).
/// Simulates gravity, inertia, root stiffness, length preservation, and sphere push-out against
/// the head, chest, and shoulders so long hair flows naturally instead of sticking straight and clipping.
/// </summary>
[Library( "brutal_hair_physics" )]
public sealed class BrutalHairPhysics : Component
{
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public float Gravity { get; set; } = 420f;
	[Property] public float Damping { get; set; } = 0.90f;
	[Property] public float RootStiffness { get; set; } = 0.12f;
	[Property] public float TipStiffness { get; set; } = 0.02f;

	sealed class HairNode
	{
		public int BoneIndex;
		public string ParentBoneName;
		public int ParentNodeIndex; // -1 if parent is an animated rig bone (scalp/Head/HairMain)
		public int ChildNodeIndex = -1;
		public Vector3 RestOffsetFromParent;
		public Rotation RestRotFromParent;
		public Vector3 RestBoneDir;
		public float SegmentLength;
		public float Stiffness;
		public Vector3 WorldPos;
		public Vector3 PrevWorldPos;
		public Rotation WorldRot;
	}

	readonly record struct BodyColliderSpec( string BoneName, Vector3 LocalOffset, float Radius );
	readonly record struct BodyCapsuleSpec( string BoneA, string BoneB, float Radius );

	readonly List<HairNode> _nodes = [];
	readonly List<BodyColliderSpec> _colliders = [];
	readonly List<BodyCapsuleSpec> _capsules = [];
	readonly List<(Vector3 Center, float Radius)> _worldColliders = [];
	readonly List<(Vector3 A, Vector3 B, float Radius)> _worldCapsules = [];
	Model _initializedModel;
	bool _primed;

	public static bool HasHairChains( Model model )
	{
		if ( model?.Bones is null )
			return false;

		int count = 0;
		foreach ( var bone in model.Bones.AllBones )
		{
			if ( IsHairChainBone( bone.Name ) && ++count >= 2 )
				return true;
		}
		return false;
	}

	static bool IsHairChainBone( string name )
	{
		if ( string.IsNullOrEmpty( name ) || name.Length < 5 )
			return false;

		// Match multi-segment strand bones like HairA1..5, Lf_Bk_Hair1..7, AHair1..7, HairAChunk1..7.
		return name.Contains( "Hair", StringComparison.OrdinalIgnoreCase )
			&& char.IsDigit( name[^1] );
	}

	protected override void OnStart()
	{
		base.OnStart();
		if ( !Renderer.IsValid() )
			Renderer = GetComponentInChildren<SkinnedModelRenderer>();

		BuildChains();
	}

	void BuildChains()
	{
		_nodes.Clear();
		_colliders.Clear();
		_capsules.Clear();
		_primed = false;
		_initializedModel = null;

		if ( !Renderer.IsValid() || Renderer.Model?.Bones is null )
			return;

		var model = Renderer.Model;
		_initializedModel = model;

		var allBones = model.Bones.AllBones.OrderBy( b => b.Index ).ToArray();
		var hairBones = new HashSet<int>();
		foreach ( var b in allBones )
		{
			if ( IsHairChainBone( b.Name ) )
				hairBones.Add( b.Index );
		}

		if ( hairBones.Count < 2 )
			return;

		if ( !Renderer.CreateBoneObjects )
			Renderer.CreateBoneObjects = true;

		// Order hair bones by depth so parents are always simulated before their children.
		int Depth( BoneCollection.Bone b )
		{
			int d = 0;
			var p = b.Parent;
			while ( p is not null && d < 64 ) { d++; p = p.Parent; }
			return d;
		}

		var ordered = allBones
			.Where( b => hairBones.Contains( b.Index ) )
			.OrderBy( Depth )
			.ThenBy( b => b.Index )
			.ToList();

		var boneToNode = new Dictionary<int, int>();

		foreach ( var bone in ordered )
		{
			if ( bone.Parent is null )
				continue;

			int parentIdx = bone.Parent.Index;
			int parentNodeIdx = boneToNode.TryGetValue( parentIdx, out var pn ) ? pn : -1;

			var parentBind = bone.Parent.LocalTransform;
			var boneBind = bone.LocalTransform;
			var rel = parentBind.ToLocal( boneBind );
			float segLen = rel.Position.Length;
			if ( segLen < 0.15f )
				continue;

			int chainDepth = 0;
			int walk = parentNodeIdx;
			while ( walk >= 0 && chainDepth < 16 )
			{
				chainDepth++;
				walk = _nodes[walk].ParentNodeIndex;
			}

			float t = Math.Clamp( chainDepth / 3f, 0f, 1f );
			float stiffness = RootStiffness.LerpTo( TipStiffness, t );

			int nodeIdx = _nodes.Count;
			boneToNode[bone.Index] = nodeIdx;

			_nodes.Add( new HairNode
			{
				BoneIndex = bone.Index,
				ParentBoneName = bone.Parent.Name,
				ParentNodeIndex = parentNodeIdx,
				RestOffsetFromParent = rel.Position,
				RestRotFromParent = rel.Rotation,
				RestBoneDir = Vector3.Down,
				SegmentLength = segLen,
				Stiffness = stiffness
			} );

			if ( parentNodeIdx >= 0 && _nodes[parentNodeIdx].ChildNodeIndex < 0 )
			{
				_nodes[parentNodeIdx].ChildNodeIndex = nodeIdx;
				var parentToChild = boneBind.Position - parentBind.Position;
				if ( parentToChild.LengthSquared > 0.01f )
					_nodes[parentNodeIdx].RestBoneDir = (parentBind.Rotation.Inverse * parentToChild.Normal).Normal;
			}
		}

		if ( _nodes.Count == 0 )
			return;

		// Build snug body spheres + neck/spine/clavicle capsules, automatically clamped to each
		// character's bind-pose hair clearance so hair NEVER floats off the scalp or neck in rest pose.
		float charHeight = Math.Clamp( model.Bounds.Size.z, 40f, 180f );
		float s = charHeight / 70f;
		bool thickNeck = model.Bones.GetBone( "Neck2" ) is not null;

		// Collect non-root hair bind positions in model space so we can clamp every collider strictly inside them.
		var hairBindPositions = new List<Vector3>( _nodes.Count );
		foreach ( var node in _nodes )
		{
			if ( node.ParentNodeIndex >= 0 && model.Bones.AllBones.FirstOrDefault( b => b.Index == node.BoneIndex ) is { } hb )
				hairBindPositions.Add( hb.LocalTransform.Position );
		}

		float ClampRadiusToHair( Vector3 center, float desiredRadius )
		{
			float minDist = float.MaxValue;
			foreach ( var hp in hairBindPositions )
			{
				float d = hp.Distance( center );
				if ( d < minDist ) minDist = d;
			}
			float maxAllowed = minDist < float.MaxValue ? minDist * 0.90f : desiredRadius;
			return MathF.Min( desiredRadius, maxAllowed );
		}

		float ClampCapsuleToHair( Vector3 a, Vector3 b, float desiredRadius )
		{
			var ab = b - a;
			float abLenSq = ab.LengthSquared;
			float minDist = float.MaxValue;
			foreach ( var hp in hairBindPositions )
			{
				float frac = abLenSq > 0.0001f ? Math.Clamp( Vector3.Dot( hp - a, ab ) / abLenSq, 0f, 1f ) : 0f;
				float d = hp.Distance( a + ab * frac );
				if ( d < minDist ) minDist = d;
			}
			float maxAllowed = minDist < float.MaxValue ? minDist * 0.90f : desiredRadius;
			return MathF.Min( desiredRadius, maxAllowed );
		}

		BoneCollection.Bone FindBone( params string[] names )
		{
			foreach ( var n in names )
			{
				if ( model.Bones.GetBone( n ) is { } b )
					return b;
			}
			return null;
		}

		void TryAddSphere( BoneCollection.Bone bone, float desiredRadius, Vector3 modelSpaceOffset = default )
		{
			if ( bone is null ) return;
			var worldCenter = bone.LocalTransform.Position + modelSpaceOffset * s;
			float r = ClampRadiusToHair( worldCenter, desiredRadius * s );
			if ( r >= 1.2f )
			{
				var localOff = bone.LocalTransform.PointToLocal( worldCenter );
				_colliders.Add( new BodyColliderSpec( bone.Name, localOff, r ) );
			}
		}

		void TryAddCapsule( BoneCollection.Bone a, BoneCollection.Bone b, float desiredRadius )
		{
			if ( a is null || b is null ) return;
			float r = ClampCapsuleToHair( a.LocalTransform.Position, b.LocalTransform.Position, desiredRadius * s );
			if ( r >= 1.2f )
				_capsules.Add( new BodyCapsuleSpec( a.Name, b.Name, r ) );
		}

		var head = FindBone( "Head" );
		var neck3 = FindBone( "Neck3" );
		var neck2 = FindBone( "Neck2" );
		var neck1 = FindBone( "Neck1", "Neck" );
		var spineTop = FindBone( "SpineTop", "Spine3" );
		var spineMid = FindBone( "Spine2", "Spine1" );
		var lfClav = FindBone( "Lf_Clavicle" );
		var rtClav = FindBone( "Rt_Clavicle" );
		var lfShld = FindBone( "Lf_Shoulder" );
		var rtShld = FindBone( "Rt_Shoulder" );

		TryAddSphere( head, thickNeck ? 5.6f : 4.2f );
		TryAddSphere( spineTop, 6.8f );
		TryAddSphere( spineMid, 6.5f );
		// Forward-offset chest/pectoral spheres so front hair strands drape over the chest instead of dipping in.
		TryAddSphere( spineTop, 7.6f, new Vector3( 3.6f, 0f, -1.0f ) );
		TryAddSphere( spineMid, 7.4f, new Vector3( 3.4f, 0f, 0.5f ) );
		TryAddSphere( lfShld, 4.6f );
		TryAddSphere( rtShld, 4.6f );

		float neckRadius = thickNeck ? 7.4f : 3.8f;
		var neckChain = new List<BoneCollection.Bone>( 5 );
		if ( spineTop is not null ) neckChain.Add( spineTop );
		if ( neck1 is not null ) neckChain.Add( neck1 );
		if ( neck2 is not null ) neckChain.Add( neck2 );
		if ( neck3 is not null ) neckChain.Add( neck3 );
		if ( head is not null ) neckChain.Add( head );
		for ( int i = 0; i + 1 < neckChain.Count; i++ )
			TryAddCapsule( neckChain[i], neckChain[i + 1], neckRadius );

		TryAddCapsule( spineMid, spineTop, 7.2f );
		TryAddCapsule( lfShld, rtShld, 6.4f );
		TryAddCapsule( lfClav, lfShld, 5.0f );
		TryAddCapsule( rtClav, rtShld, 5.0f );
	}

	protected override void OnUpdate()
	{
		if ( Application.IsHeadless || !Renderer.IsValid() || Renderer.Model is null )
			return;

		if ( Renderer.Model != _initializedModel )
			BuildChains();

		if ( _nodes.Count == 0 )
			return;

		// Skip distant hair simulation for performance.
		if ( Scene.Camera.IsValid() && Scene.Camera.WorldPosition.DistanceSquared( WorldPosition ) > 1400f * 1400f )
			return;

		float dt = Math.Clamp( Time.Delta, 0.0001f, 1f / 30f );
		float floorZ = WorldPosition.z + 2f;

		// Refresh world-space body collision spheres and neck/torso capsules.
		_worldColliders.Clear();
		foreach ( var c in _colliders )
		{
			if ( Renderer.TryGetBoneTransform( c.BoneName, out var bp ) )
				_worldColliders.Add( (bp.PointToWorld( c.LocalOffset ), c.Radius) );
		}

		_worldCapsules.Clear();
		foreach ( var cap in _capsules )
		{
			if ( Renderer.TryGetBoneTransform( cap.BoneA, out var a )
				&& Renderer.TryGetBoneTransform( cap.BoneB, out var b ) )
			{
				_worldCapsules.Add( (a.Position, b.Position, cap.Radius) );
			}
		}

		// Step 1: Verlet integrate node positions + enforce length & body sphere constraints.
		for ( int i = 0; i < _nodes.Count; i++ )
		{
			var node = _nodes[i];
			global::Transform parentWorld;

			if ( node.ParentNodeIndex >= 0 )
			{
				var p = _nodes[node.ParentNodeIndex];
				parentWorld = new global::Transform( p.WorldPos, p.WorldRot, Renderer.WorldScale );
			}
			else if ( !Renderer.TryGetBoneTransform( node.ParentBoneName, out parentWorld ) )
			{
				continue;
			}

			var restWorldPos = parentWorld.PointToWorld( node.RestOffsetFromParent );
			var restWorldRot = parentWorld.Rotation * node.RestRotFromParent;

			if ( !_primed )
			{
				node.WorldPos = restWorldPos;
				node.PrevWorldPos = restWorldPos;
				node.WorldRot = restWorldRot;
				continue;
			}

			// Root hair bones stay anchored at the scalp; child segments swing freely.
			if ( node.ParentNodeIndex < 0 )
			{
				node.PrevWorldPos = node.WorldPos;
				node.WorldPos = restWorldPos;
				node.WorldRot = restWorldRot;
				continue;
			}

			var vel = (node.WorldPos - node.PrevWorldPos) * Damping;
			// Clamp extreme velocity spikes (e.g. spawn/teleport).
			if ( vel.LengthSquared > 400f )
				vel = vel.Normal * 20f;

			var nextPos = node.WorldPos + vel + Vector3.Down * (Gravity * dt * dt);

			// Gentle spring back toward animated rest pose so hair keeps volume and follows headbanging.
			nextPos = nextPos.LerpTo( restWorldPos, node.Stiffness );

			// Enforce segment length + push outside body spheres/capsules (2 passes to prevent re-clipping).
			float segLen = node.SegmentLength * Renderer.WorldScale.z;
			for ( int pass = 0; pass < 2; pass++ )
			{
				nextPos = ConstrainDistance( parentWorld.Position, nextPos, segLen );

				for ( int ci = 0; ci < _worldColliders.Count; ci++ )
				{
					var (center, radius) = _worldColliders[ci];
					var diff = nextPos - center;
					float distSq = diff.LengthSquared;
					if ( distSq < radius * radius )
					{
						var pushDir = distSq > 0.0001f ? diff / MathF.Sqrt( distSq ) : Vector3.Backward;
						nextPos = center + pushDir * radius;
					}
				}

				for ( int ci = 0; ci < _worldCapsules.Count; ci++ )
				{
					var (a, b, radius) = _worldCapsules[ci];
					var ab = b - a;
					float abLenSq = ab.LengthSquared;
					float frac = abLenSq > 0.0001f ? Math.Clamp( Vector3.Dot( nextPos - a, ab ) / abLenSq, 0f, 1f ) : 0f;
					var closest = a + ab * frac;
					var diff = nextPos - closest;
					float distSq = diff.LengthSquared;
					if ( distSq < radius * radius )
					{
						var pushDir = distSq > 0.0001f ? diff / MathF.Sqrt( distSq ) : Vector3.Backward;
						nextPos = closest + pushDir * radius;
					}
				}

				if ( nextPos.z < floorZ )
					nextPos.z = floorZ;
			}

			nextPos = ConstrainDistance( parentWorld.Position, nextPos, segLen );

			node.PrevWorldPos = node.WorldPos;
			node.WorldPos = nextPos;
			node.WorldRot = restWorldRot;
		}

		// Step 2: Aim each bone's rotation toward its simulated child so mesh skinning bends smoothly.
		for ( int i = 0; i < _nodes.Count; i++ )
		{
			var node = _nodes[i];
			if ( node.ChildNodeIndex >= 0 )
			{
				var child = _nodes[node.ChildNodeIndex];
				var actualDir = (child.WorldPos - node.WorldPos).Normal;
				var restDirWorld = (node.WorldRot * node.RestBoneDir).Normal;
				if ( actualDir.LengthSquared > 0.01f && restDirWorld.LengthSquared > 0.01f )
				{
					var swing = Rotation.FromToRotation( restDirWorld, actualDir );
					node.WorldRot = swing * node.WorldRot;
				}
			}

			var boneObj = Renderer.GetBoneObject( node.BoneIndex );
			if ( !boneObj.IsValid() )
				continue;

			boneObj.Flags |= GameObjectFlags.ProceduralBone;
			boneObj.WorldPosition = node.WorldPos;
			boneObj.WorldRotation = node.WorldRot;
		}

		_primed = true;
	}

	static Vector3 ConstrainDistance( Vector3 anchor, Vector3 point, float length )
	{
		var delta = point - anchor;
		float d = delta.Length;
		return d > 0.0001f ? anchor + (delta / d) * length : anchor + Vector3.Down * length;
	}
}
