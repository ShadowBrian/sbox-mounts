using System;

namespace BrutalLegend;

public sealed partial class BrutalModel
{
	readonly record struct RagdollSpec(
		string[] Names,
		int ParentSlot,
		int ChildTargetSlot,
		float MassFraction,
		float SwingLimit,
		float TwistMin,
		float TwistMax,
		bool IsSphere = false );

	// Standard Brütal Legend biped hierarchy (shared across Eddie, Ophelia, Lars, Ozzy, Titans, etc.).
	// Note: In Buddha biped rigs, Root (at hip height) is the parent of BOTH Pelvis and Spine1,
	// so Slot 0 binds to Root (common ancestor of legs and spine) so the waist never separates.
	static readonly RagdollSpec[] BipedSpecs =
	[
		new( ["Root", "Pelvis"],        -1,  1, 0.18f,  0f,    0f,   0f ), // 0: Root/Pelvis (common ancestor)
		new( ["Spine2", "Spine1"],       0,  2, 0.17f, 25f,  -20f,  20f ), // 1: Lower/Mid Spine
		new( ["SpineTop", "Spine3"],     1,  3, 0.17f, 25f,  -20f,  20f ), // 2: Upper Chest
		new( ["Head", "Neck1"],          2, -1, 0.08f, 40f,  -45f,  45f, IsSphere: true ), // 3: Head
		new( ["Lf_Leg"],                 0,  5, 0.08f, 60f,  -30f,  30f ), // 4: Left Thigh
		new( ["Lf_Knee"],                4,  6, 0.05f, 65f,  -10f,  10f ), // 5: Left Calf
		new( ["Lf_Ankle"],               5, -1, 0.02f, 30f,  -15f,  15f ), // 6: Left Foot
		new( ["Rt_Leg"],                 0,  8, 0.08f, 60f,  -30f,  30f ), // 7: Right Thigh
		new( ["Rt_Knee"],                7,  9, 0.05f, 65f,  -10f,  10f ), // 8: Right Calf
		new( ["Rt_Ankle"],               8, -1, 0.02f, 30f,  -15f,  15f ), // 9: Right Foot
		new( ["Lf_Shoulder"],            2, 11, 0.04f, 75f,  -45f,  45f ), // 10: Left Upper Arm
		new( ["Lf_Elbow"],              10, 12, 0.03f, 70f,  -15f,  15f ), // 11: Left Forearm
		new( ["Lf_Wrist"],              11, -1, 0.015f, 45f, -20f,  20f, IsSphere: true ), // 12: Left Hand
		new( ["Rt_Shoulder"],            2, 14, 0.04f, 75f,  -45f,  45f ), // 13: Right Upper Arm
		new( ["Rt_Elbow"],              13, 15, 0.03f, 70f,  -15f,  15f ), // 14: Right Forearm
		new( ["Rt_Wrist"],              14, -1, 0.015f, 45f, -20f,  20f, IsSphere: true ), // 15: Right Hand
	];

	void AddPhysics( ModelBuilder builder, BudhaRig rig, Transform[] bindPoses, Lod0Geometry lod0 )
	{
		if ( lod0.AllPositions.Count < 4 )
			return;

		// Try articulated ragdoll for skinned biped characters (excluding standalone accessories).
		if ( rig is not null && bindPoses is not null && lod0.HasSkinnedSubmesh
			&& !entry.FullPath.Contains( "accessories", StringComparison.OrdinalIgnoreCase )
			&& TryAddBipedRagdoll( builder, rig, bindPoses, lod0 ) )
		{
			return;
		}

		AddStaticOrPropCollision( builder, lod0 );
	}

	bool TryAddBipedRagdoll( ModelBuilder builder, BudhaRig rig, Transform[] bindPoses, Lod0Geometry lod0 )
	{
		var boneByName = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < rig.Bones.Length; i++ )
		{
			if ( !string.IsNullOrEmpty( rig.Bones[i].Name ) )
				boneByName.TryAdd( rig.Bones[i].Name, i );
		}

		// Resolve each ragdoll slot to a rig bone index.
		var slotBone = new int[BipedSpecs.Length];
		Array.Fill( slotBone, -1 );
		var usedBones = new HashSet<int>();
		int matched = 0;

		for ( int s = 0; s < BipedSpecs.Length; s++ )
		{
			foreach ( var candidate in BipedSpecs[s].Names )
			{
				if ( boneByName.TryGetValue( candidate, out int idx ) && usedBones.Add( idx ) )
				{
					slotBone[s] = idx;
					matched++;
					break;
				}
			}
		}

		// Need a root/pelvis bone plus Pelvis/legs/torso bones to confirm a real biped ragdoll.
		if ( slotBone[0] < 0 || !boneByName.ContainsKey( "Pelvis" ) || matched < 6 )
			return false;

		// Map every rig bone to its nearest ancestor ragdoll slot so vertex clouds roll up cleanly.
		var boneToSlot = new Dictionary<int, int>();
		for ( int s = 0; s < BipedSpecs.Length; s++ )
		{
			if ( slotBone[s] >= 0 )
				boneToSlot[slotBone[s]] = s;
		}

		var slotLocalVerts = new List<Vector3>[BipedSpecs.Length];
		for ( int s = 0; s < BipedSpecs.Length; s++ )
			slotLocalVerts[s] = [];

		foreach ( var (boneIdx, verts) in lod0.BoneVertices )
		{
			int cur = boneIdx;
			int slot = -1;
			int guard = 0;
			while ( cur >= 0 && cur < rig.Bones.Length && guard++ < 64 )
			{
				if ( boneToSlot.TryGetValue( cur, out slot ) )
					break;
				cur = rig.Bones[cur].ParentIndex;
			}

			if ( slot < 0 )
				continue;

			var pose = bindPoses[slotBone[slot]];
			var dst = slotLocalVerts[slot];
			foreach ( var v in verts )
				dst.Add( pose.PointToLocal( v ) );
		}

		var bounds = BBox.FromPoints( lod0.AllPositions );
		float height = MathF.Max( bounds.Size.z, 24f );
		float scaleRatio = height / 70f;
		float totalMass = Math.Clamp( 80f * scaleRatio * scaleRatio * scaleRatio, 40f, 2000f );
		var surface = Surface.FindByName( "flesh" );

		var slotBodyIndex = new int[BipedSpecs.Length];
		Array.Fill( slotBodyIndex, -1 );
		int nextBody = 0;
		float addedMass = 0f;

		for ( int s = 0; s < BipedSpecs.Length; s++ )
		{
			int bIdx = slotBone[s];
			if ( bIdx < 0 )
				continue;

			// Ensure parent exists (or walk up to an existing ancestor slot).
			int parentSlot = FindResolvedParentSlot( s, slotBodyIndex );
			if ( s > 0 && parentSlot < 0 )
				continue;

			var spec = BipedSpecs[s];
			var pose = bindPoses[bIdx];
			float bodyMass = MathF.Max( totalMass * spec.MassFraction, 1.0f );

			var body = builder.AddBody( bodyMass, surface, rig.Bones[bIdx].Name )
				.SetBindPose( pose )
				.SetDamping( 0.05f, 0.5f );

			AddRagdollPartShape( body, spec, s, bIdx, slotBone, bindPoses, slotLocalVerts[s], height );

			slotBodyIndex[s] = nextBody++;
			addedMass += bodyMass;
		}

		if ( nextBody < 2 )
			return false;

		// Connect each child body to its resolved parent body at the child bone's bind pose.
		for ( int s = 1; s < BipedSpecs.Length; s++ )
		{
			int childBody = slotBodyIndex[s];
			if ( childBody < 0 )
				continue;

			int parentSlot = FindResolvedParentSlot( s, slotBodyIndex );
			if ( parentSlot < 0 )
				continue;

			int parentBody = slotBodyIndex[parentSlot];
			var parentPose = bindPoses[slotBone[parentSlot]];
			var childPose = bindPoses[slotBone[s]];

			// Joint frame sits at the child bone's origin & orientation.
			var parentFrame = parentPose.ToLocal( childPose );
			var childFrame = Transform.Zero;

			var spec = BipedSpecs[s];
			float bodyMass = MathF.Max( totalMass * spec.MassFraction, 1.0f );

			try
			{
				builder.AddBallJoint( parentBody, childBody, parentFrame, childFrame, false )
					.WithSwingLimit( Math.Clamp( spec.SwingLimit, 5f, 89f ) )
					.WithTwistLimit( spec.TwistMin, spec.TwistMax )
					.WithTargetVelocity( Vector3.Zero )
					.WithMaxTorque( bodyMass * 12f );
			}
			catch ( Exception e )
			{
				Log.Warning( $"Ragdoll joint {rig.Bones[slotBone[parentSlot]].Name}->{rig.Bones[slotBone[s]].Name} failed: {e.Message}" );
			}
		}

		builder.WithMass( addedMass );
		return true;
	}

	static int FindResolvedParentSlot( int slot, int[] slotBodyIndex )
	{
		int p = BipedSpecs[slot].ParentSlot;
		while ( p >= 0 )
		{
			if ( slotBodyIndex[p] >= 0 )
				return p;
			p = BipedSpecs[p].ParentSlot;
		}
		return -1;
	}

	static void AddRagdollPartShape(
		PhysicsBodyBuilder body,
		RagdollSpec spec,
		int slot,
		int boneIdx,
		int[] slotBone,
		Transform[] bindPoses,
		List<Vector3> localVerts,
		float characterHeight )
	{
		float minRadius = MathF.Max( characterHeight * 0.028f, 1.5f );
		float maxRadius = MathF.Max( characterHeight * 0.14f, 6f );
		var pose = bindPoses[boneIdx];

		// Pelvis/Root body: span a hip capsule between the left and right thighs for a solid base.
		if ( slot == 0 && slotBone[4] >= 0 && slotBone[7] >= 0 )
		{
			var lfHip = pose.PointToLocal( bindPoses[slotBone[4]].Position );
			var rtHip = pose.PointToLocal( bindPoses[slotBone[7]].Position );
			float hipSpan = lfHip.Distance( rtHip );
			if ( hipSpan > 1f )
			{
				float hipRadius = Math.Clamp( hipSpan * 0.48f, minRadius, maxRadius );
				body.AddCapsule( new Capsule( lfHip, rtHip, hipRadius ) );
				return;
			}
		}

		// Limb or spine segment with a known child ragdoll bone: build a capsule along the segment.
		if ( !spec.IsSphere && spec.ChildTargetSlot >= 0 && slotBone[spec.ChildTargetSlot] >= 0 )
		{
			var childLocal = pose.PointToLocal( bindPoses[slotBone[spec.ChildTargetSlot]].Position );
			float segLen = childLocal.Length;

			if ( segLen > minRadius * 0.5f )
			{
				var dir = childLocal / segLen;
				float radius = EstimatePerpendicularRadius( localVerts, dir, segLen, segLen * 0.28f );
				float upper = MathF.Max( minRadius, MathF.Min( maxRadius, segLen * 0.55f ) );
				radius = Math.Clamp( radius, minRadius, upper );

				float inset = MathF.Min( radius * 0.5f, segLen * 0.25f );
				var a = dir * inset;
				var b = dir * MathF.Max( segLen - inset, inset + 0.25f );
				body.AddCapsule( new Capsule( a, b, radius ) );
				return;
			}
		}

		// Terminal part (Head, Foot, Hand) or torso fallback: fit to local vertex cloud.
		if ( localVerts.Count >= 4 )
		{
			var localBounds = BBox.FromPoints( localVerts );
			var center = localBounds.Center;
			var size = localBounds.Size;

			if ( spec.IsSphere )
			{
				float r = Math.Clamp( (size.x + size.y + size.z) / 6f, minRadius, maxRadius );
				body.AddSphere( new Sphere( center, r ) );
				return;
			}

			// Capsule along the longest axis of the local bounding box.
			float maxDim = MathF.Max( size.x, MathF.Max( size.y, size.z ) );
			float midDim = (size.x + size.y + size.z - maxDim) * 0.5f;
			float rCap = Math.Clamp( midDim * 0.45f, minRadius, maxRadius );
			float halfSpan = MathF.Max( maxDim * 0.5f - rCap, 0.25f );

			Vector3 axis = size.x >= size.y && size.x >= size.z ? Vector3.Forward
				: size.y >= size.z ? Vector3.Left
				: Vector3.Up;

			body.AddCapsule( new Capsule( center - axis * halfSpan, center + axis * halfSpan, rCap ) );
			return;
		}

		// Final fallback: small sphere at bone origin.
		float fallbackR = Math.Clamp( characterHeight * (slot <= 3 ? 0.07f : 0.04f), minRadius, maxRadius );
		body.AddSphere( new Sphere( Vector3.Zero, fallbackR ) );
	}

	static float EstimatePerpendicularRadius( List<Vector3> localVerts, Vector3 dir, float segLen, float fallback )
	{
		if ( localVerts.Count < 4 )
			return fallback;

		float sum = 0f;
		int count = 0;
		foreach ( var v in localVerts )
		{
			float proj = Vector3.Dot( v, dir );
			if ( proj < -segLen * 0.1f || proj > segLen * 1.1f )
				continue;

			var perp = v - dir * proj;
			sum += perp.Length;
			count++;
		}

		return count >= 4 ? (sum / count) * 1.15f : fallback;
	}

	void AddStaticOrPropCollision( ModelBuilder builder, Lod0Geometry lod0 )
	{
		var bounds = BBox.FromPoints( lod0.AllPositions );
		var size = bounds.Size;
		float maxExtent = MathF.Max( size.x, MathF.Max( size.y, size.z ) );

		string pathLower = entry.FullPath.Replace( '\\', '/' ).ToLowerInvariant();
		bool isArchitecture = pathLower.StartsWith( "environments/" )
			|| pathLower.StartsWith( "buildings/" )
			|| pathLower.StartsWith( "worlds/" )
			|| maxExtent > 256f;

		if ( isArchitecture && lod0.AllIndices.Count >= 3 )
		{
			try
			{
				builder.AddCollisionMesh( lod0.AllPositions, lod0.AllIndices );
				return;
			}
			catch ( Exception e )
			{
				Log.Warning( $"Collision mesh build failed {entry.FullPath}: {e.Message}" );
			}
		}

		// Dynamic-physics-friendly convex hull(s) so props, weapons, and vehicles work with physgun.
		float volumeCubicFeet = MathF.Max( (size.x * size.y * size.z) / 1728f, 0.1f );
		float mass = Math.Clamp( volumeCubicFeet * 12f, 5f, 2000f );
		var surface = Surface.FindByName( "default" );

		try
		{
			var body = builder.AddBody( mass, surface );
			var simplify = new PhysicsBodyBuilder.HullSimplify { Method = PhysicsBodyBuilder.SimplifyMethod.IVR };

			if ( lod0.SubmeshPoints.Count is >= 2 and <= 8 )
			{
				int hullsAdded = 0;
				foreach ( var subPts in lod0.SubmeshPoints )
				{
					if ( subPts.Length < 4 )
						continue;

					body.AddHull( subPts, simplify: simplify );
					hullsAdded++;
				}

				if ( hullsAdded > 0 )
				{
					builder.WithMass( mass );
					return;
				}
			}

			body.AddHull( lod0.AllPositions.ToArray(), simplify: simplify );
			builder.WithMass( mass );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Collision hull build failed {entry.FullPath}: {e.Message}" );
		}
	}
}
