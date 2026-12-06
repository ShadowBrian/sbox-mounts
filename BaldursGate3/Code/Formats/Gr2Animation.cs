using System;
using System.Collections.Generic;

namespace BaldursGate3.Formats;

/// <summary>
/// Decodes Granny 3D (<c>.GR2</c>) skeletal animation clips, including Granny 2.x Curve2
/// B-spline formats (constant, uncompressed, quantized 3D positions, and compressed 4D quaternions),
/// and samples them into s&amp;box parent-local bone <see cref="Transform"/> frames.
/// </summary>
internal sealed class Gr2Animation
{
	const float UnitScale = 39.37f;
	static readonly Rotation Basis = new( 0.5f, 0.5f, 0.5f, 0.5f );

	// Granny 2.x standard 16-entry quaternion scale/offset lookup tables for D4nK16uC15u and D4nK8uC7u.
	static readonly float[] QuatScales =
	[
		1.41421356f, 0.70710678f, 0.35355339f, 0.35355339f,
		0.35355339f, 0.17677670f, 0.17677670f, 0.17677670f,
		-1.41421356f, -0.70710678f, -0.35355339f, -0.35355339f,
		-0.35355339f, -0.17677670f, -0.17677670f, -0.17677670f
	];

	static readonly float[] QuatOffsets =
	[
		-0.70710678f, -0.35355339f, -0.53033009f, -0.17677670f,
		0.17677670f, -0.17677670f, -0.08838835f, 0.0f,
		0.70710678f, 0.35355339f, 0.53033009f, 0.17677670f,
		-0.17677670f, 0.17677670f, 0.08838835f, 0.0f
	];

	public string Name { get; init; }
	public float Duration { get; init; }
	public float FrameRate { get; init; }
	public int FrameCount { get; init; }
	public Dictionary<string, Track> Tracks { get; } = new( StringComparer.OrdinalIgnoreCase );

	public sealed class Track
	{
		public Curve3 Position { get; init; }
		public Curve4 Orientation { get; init; }
	}

	public readonly struct Curve3
	{
		public readonly bool IsIdentity;
		public readonly int Degree;
		public readonly float[] Knots;
		public readonly Vector3[] Controls;

		public Curve3( bool isIdentity, int degree, float[] knots, Vector3[] controls )
		{
			IsIdentity = isIdentity;
			Degree = degree;
			Knots = knots;
			Controls = controls;
		}

		public Vector3 Sample( float t, Vector3 fallback )
		{
			if ( IsIdentity || Controls is null || Controls.Length == 0 )
				return fallback;

			if ( Controls.Length == 1 || Knots is null || Knots.Length <= 1 )
				return Controls[0];

			return EvaluateBSpline3( Knots, Controls, Degree, t );
		}
	}

	public readonly struct Curve4
	{
		public readonly bool IsIdentity;
		public readonly int Degree;
		public readonly float[] Knots;
		public readonly Vector4[] Controls;

		public Curve4( bool isIdentity, int degree, float[] knots, Vector4[] controls )
		{
			IsIdentity = isIdentity;
			Degree = degree;
			Knots = knots;
			Controls = controls;
		}

		public Rotation Sample( float t, Rotation fallback )
		{
			if ( IsIdentity || Controls is null || Controls.Length == 0 )
				return fallback;

			Vector4 q = Controls.Length == 1 || Knots is null || Knots.Length <= 1
				? Controls[0]
				: EvaluateBSpline4( Knots, Controls, Degree, t );

			var lenSq = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
			if ( !float.IsFinite( lenSq ) || lenSq < 1e-8f )
				return fallback;

			var inv = 1f / MathF.Sqrt( lenSq );
			return new Rotation( q.x * inv, q.y * inv, q.z * inv, q.w * inv );
		}
	}

	public static Gr2Animation Open( byte[] data )
	{
		var file = Gr2File.Open( data );

		if ( !file.TryFind( file.RootType, "Animations", out var anims, out var animsOffset ) )
			return null;

		var (animArray, animCount) = file.ReadArray( file.RootObject + animsOffset );
		if ( animCount == 0 )
			return null;

		var animPtr = file.ReadPointer( animArray );
		if ( animPtr == 0 )
			return null;

		var animType = anims.Children;
		var name = file.TryFind( animType, "Name", out _, out var nameOff )
			? file.ReadString( file.ReadPointer( animPtr + nameOff ) )
			: string.Empty;

		var duration = file.TryFind( animType, "Duration", out _, out var durOff )
			? file.ReadFloat( animPtr + durOff )
			: 0f;

		var timeStep = file.TryFind( animType, "TimeStep", out _, out var stepOff )
			? file.ReadFloat( animPtr + stepOff )
			: ( 1f / 30f );

		if ( !float.IsFinite( timeStep ) || timeStep <= 1e-4f )
			timeStep = 1f / 30f;

		var fps = Math.Clamp( 1f / timeStep, 1f, 120f );
		var frameCount = Math.Max( 1, (int)MathF.Round( duration * fps ) + 1 );
		if ( frameCount > 3600 )
			frameCount = 3600;

		var result = new Gr2Animation
		{
			Name = name,
			Duration = duration,
			FrameRate = fps,
			FrameCount = frameCount
		};

		if ( !file.TryFind( animType, "TrackGroups", out var tgs, out var tgsOffset ) )
			return result;

		var (tgArray, tgCount) = file.ReadArray( animPtr + tgsOffset );
		if ( tgCount == 0 )
			return result;

		var tgType = tgs.Children;
		if ( !file.TryFind( tgType, "TransformTracks", out var tts, out var ttsOffset ) )
			return result;

		var ttType = tts.Children;
		var ttStride = file.ListSize( ttType );
		if ( !file.TryFind( ttType, "Name", out _, out var ttNameOff ) )
			return result;

		var hasPos = TryFindCurveDataOffset( file, ttType, "PositionCurve", out var posCdOff );
		var hasOri = TryFindCurveDataOffset( file, ttType, "OrientationCurve", out var oriCdOff );

		for ( var g = 0; g < tgCount; g++ )
		{
			var tgPtr = file.ReadPointer( tgArray + g * 8 );
			if ( tgPtr == 0 )
				continue;

			var (ttArray, ttCount) = file.ReadArray( tgPtr + ttsOffset );
			for ( var i = 0; i < ttCount; i++ )
			{
				var at = ttArray + i * ttStride;
				var boneNamePtr = file.ReadPointer( at + ttNameOff );
				if ( boneNamePtr == 0 )
					continue;

				var boneName = file.ReadString( boneNamePtr );
				if ( string.IsNullOrEmpty( boneName ) )
					continue;

				var posCurve = hasPos ? ReadCurve3( file, at + posCdOff ) : new Curve3( true, 0, null, null );
				var oriCurve = hasOri ? ReadCurve4( file, at + oriCdOff ) : new Curve4( true, 0, null, null );

				result.Tracks[boneName] = new Track
				{
					Position = posCurve,
					Orientation = oriCurve
				};
			}
		}

		return result;
	}

	/// <summary>
	/// Samples all frames of this clip for a skeleton's bones, returning parent-local s&amp;box transforms.
	/// </summary>
	public Transform[][] SampleFrames( IReadOnlyList<(string Name, Transform LocalBindPose)> bones )
	{
		var boneCount = bones.Count;
		var trackMap = new Track[boneCount];
		for ( var i = 0; i < boneCount; i++ )
			Tracks.TryGetValue( bones[i].Name, out trackMap[i] );

		var frames = new Transform[FrameCount][];
		var invFps = 1f / FrameRate;

		for ( var f = 0; f < FrameCount; f++ )
		{
			var t = Math.Min( f * invFps, Duration );
			var pose = new Transform[boneCount];

			for ( var b = 0; b < boneCount; b++ )
			{
				var bind = bones[b].LocalBindPose;
				var track = trackMap[b];
				if ( track is null )
				{
					pose[b] = bind;
					continue;
				}

				var pos = bind.Position;
				if ( !track.Position.IsIdentity && track.Position.Controls is { Length: > 0 } )
				{
					var rawPos = track.Position.Sample( t, Vector3.Zero );
					pos = ToBox( rawPos * UnitScale );
				}

				var rot = bind.Rotation;
				if ( !track.Orientation.IsIdentity && track.Orientation.Controls is { Length: > 0 } )
				{
					var rawRot = track.Orientation.Sample( t, Rotation.Identity );
					rot = Basis * rawRot * Basis.Inverse;
				}

				pose[b] = new Transform( pos, rot );
			}

			frames[f] = pose;
		}

		return frames;
	}

	static bool TryFindCurveDataOffset( Gr2File file, int trackType, string curveName, out int totalOffset )
	{
		totalOffset = 0;
		if ( !file.TryFind( trackType, curveName, out var curveMember, out var curveOff ) )
			return false;

		if ( !file.TryFind( curveMember.Children, "CurveData", out _, out var cdOff ) )
			return false;

		totalOffset = curveOff + cdOff;
		return true;
	}

	static Curve3 ReadCurve3( Gr2File file, int variantAddr )
	{
		var typePtr = file.ReadPointer( variantAddr );
		var objPtr = file.ReadPointer( variantAddr + 8 );
		if ( typePtr == 0 || objPtr == 0 )
			return new Curve3( true, 0, null, null );

		var format = file.ReadByte( objPtr );
		var degree = file.ReadByte( objPtr + 1 );

		switch ( format )
		{
			case 2: // DaIdentity
				return new Curve3( true, 0, null, null );

			case 3: // DaConstant32f
			case 4: // D3Constant32f
			{
				if ( file.TryFind( typePtr, "Controls", out var ctrl, out var ctrlOff ) )
				{
					if ( ctrl.Kind == Gr2File.MemberKind.ReferenceToArray )
					{
						var (arr, count) = file.ReadArray( objPtr + ctrlOff );
						if ( count >= 3 )
							return new Curve3( false, 0, null, [ReadVec3( file, arr )] );
					}
					else
					{
						return new Curve3( false, 0, null, [ReadVec3( file, objPtr + ctrlOff )] );
					}
				}
				return new Curve3( true, 0, null, null );
			}

			case 1: // DaK32fC32f
			{
				if ( !file.TryFind( typePtr, "Knots", out _, out var kOff ) || !file.TryFind( typePtr, "Controls", out _, out var cOff ) )
					return new Curve3( true, 0, null, null );

				var (kArr, kCount) = file.ReadArray( objPtr + kOff );
				var (cArr, cCount) = file.ReadArray( objPtr + cOff );
				if ( kCount <= 0 || cCount < kCount * 3 )
					return new Curve3( true, 0, null, null );

				var knots = new float[kCount];
				var controls = new Vector3[kCount];
				for ( var i = 0; i < kCount; i++ )
				{
					knots[i] = file.ReadFloat( kArr + i * 4 );
					controls[i] = ReadVec3( file, cArr + i * 12 );
				}
				return new Curve3( false, degree, knots, controls );
			}

			case 10: // D3K16uC16u
			case 11: // D3K8uC8u
				return ReadQuantizedCurve3( file, typePtr, objPtr, degree, is16Bit: format == 10, singleChannel: false );

			case 17: // D3I1K16uC16u
			case 18: // D3I1K8uC8u
				return ReadQuantizedCurve3( file, typePtr, objPtr, degree, is16Bit: format == 17, singleChannel: true );

			default:
				return new Curve3( true, 0, null, null );
		}
	}

	static Curve3 ReadQuantizedCurve3( Gr2File file, int typePtr, int objPtr, int degree, bool is16Bit, bool singleChannel )
	{
		if ( !file.TryFind( typePtr, "OneOverKnotScaleTrunc", out _, out var ksOff )
			|| !file.TryFind( typePtr, "ControlScales", out _, out var sOff )
			|| !file.TryFind( typePtr, "ControlOffsets", out _, out var oOff )
			|| !file.TryFind( typePtr, "KnotsControls", out _, out var kcOff ) )
			return new Curve3( true, 0, null, null );

		var oneOverKnotScale = DecodeTruncFloat( file.ReadUShort( objPtr + ksOff ) );
		if ( !float.IsFinite( oneOverKnotScale ) || MathF.Abs( oneOverKnotScale ) < 1e-12f )
			oneOverKnotScale = 1f;

		var scale = ReadVec3( file, objPtr + sOff );
		var offset = ReadVec3( file, objPtr + oOff );
		var (kcArr, kcCount) = file.ReadArray( objPtr + kcOff );
		var stridePerKnot = singleChannel ? 2 : 4;
		var knotCount = kcCount / stridePerKnot;
		if ( knotCount <= 0 )
			return new Curve3( true, 0, null, null );

		var elemSize = is16Bit ? 2 : 1;
		var knotScale = 1f / oneOverKnotScale;
		var knots = new float[knotCount];
		var controls = new Vector3[knotCount];

		for ( var i = 0; i < knotCount; i++ )
		{
			var rawKnot = is16Bit ? file.ReadUShort( kcArr + i * elemSize ) : file.ReadByte( kcArr + i * elemSize );
			knots[i] = rawKnot * knotScale;
		}

		var ctrlBase = kcArr + knotCount * elemSize;
		for ( var i = 0; i < knotCount; i++ )
		{
			if ( singleChannel )
			{
				var raw = is16Bit ? file.ReadUShort( ctrlBase + i * elemSize ) : file.ReadByte( ctrlBase + i * elemSize );
				controls[i] = new Vector3( raw * scale.x + offset.x, raw * scale.y + offset.y, raw * scale.z + offset.z );
			}
			else
			{
				var at = ctrlBase + i * 3 * elemSize;
				float rx = is16Bit ? file.ReadUShort( at ) : file.ReadByte( at );
				float ry = is16Bit ? file.ReadUShort( at + elemSize ) : file.ReadByte( at + elemSize );
				float rz = is16Bit ? file.ReadUShort( at + elemSize * 2 ) : file.ReadByte( at + elemSize * 2 );
				controls[i] = new Vector3( rx * scale.x + offset.x, ry * scale.y + offset.y, rz * scale.z + offset.z );
			}
		}

		return new Curve3( false, degree, knots, controls );
	}

	static Curve4 ReadCurve4( Gr2File file, int variantAddr )
	{
		var typePtr = file.ReadPointer( variantAddr );
		var objPtr = file.ReadPointer( variantAddr + 8 );
		if ( typePtr == 0 || objPtr == 0 )
			return new Curve4( true, 0, null, null );

		var format = file.ReadByte( objPtr );
		var degree = file.ReadByte( objPtr + 1 );

		switch ( format )
		{
			case 2: // DaIdentity
				return new Curve4( true, 0, null, null );

			case 3: // DaConstant32f
			case 5: // D4Constant32f
			{
				if ( file.TryFind( typePtr, "Controls", out var ctrl, out var ctrlOff ) )
				{
					if ( ctrl.Kind == Gr2File.MemberKind.ReferenceToArray )
					{
						var (arr, count) = file.ReadArray( objPtr + ctrlOff );
						if ( count >= 4 )
							return new Curve4( false, 0, null, [ReadVec4( file, arr )] );
					}
					else
					{
						return new Curve4( false, 0, null, [ReadVec4( file, objPtr + ctrlOff )] );
					}
				}
				return new Curve4( true, 0, null, null );
			}

			case 1: // DaK32fC32f
			{
				if ( !file.TryFind( typePtr, "Knots", out _, out var kOff ) || !file.TryFind( typePtr, "Controls", out _, out var cOff ) )
					return new Curve4( true, 0, null, null );

				var (kArr, kCount) = file.ReadArray( objPtr + kOff );
				var (cArr, cCount) = file.ReadArray( objPtr + cOff );
				if ( kCount <= 0 || cCount < kCount * 4 )
					return new Curve4( true, 0, null, null );

				var knots = new float[kCount];
				var controls = new Vector4[kCount];
				for ( var i = 0; i < kCount; i++ )
				{
					knots[i] = file.ReadFloat( kArr + i * 4 );
					controls[i] = ReadVec4( file, cArr + i * 16 );
				}
				EnsureNeighborhood( controls );
				return new Curve4( false, degree, knots, controls );
			}

			case 8: // D4nK16uC15u
			case 9: // D4nK8uC7u
				return ReadCompressedQuatCurve( file, typePtr, objPtr, degree, is16Bit: format == 8 );

			default:
				return new Curve4( true, 0, null, null );
		}
	}

	static Curve4 ReadCompressedQuatCurve( Gr2File file, int typePtr, int objPtr, int degree, bool is16Bit )
	{
		if ( !file.TryFind( typePtr, "ScaleOffsetTableEntries", out _, out var tblOff )
			|| !file.TryFind( typePtr, "OneOverKnotScale", out _, out var ksOff )
			|| !file.TryFind( typePtr, "KnotsControls", out _, out var kcOff ) )
			return new Curve4( true, 0, null, null );

		var entries = file.ReadUShort( objPtr + tblOff );
		var oneOverKnotScale = file.ReadFloat( objPtr + ksOff );
		if ( !float.IsFinite( oneOverKnotScale ) || MathF.Abs( oneOverKnotScale ) < 1e-12f )
			oneOverKnotScale = 1f;

		var (kcArr, kcCount) = file.ReadArray( objPtr + kcOff );
		var knotCount = kcCount / 4;
		if ( knotCount <= 0 )
			return new Curve4( true, 0, null, null );

		var elemSize = is16Bit ? 2 : 1;
		var maxVal = is16Bit ? 32767f : 127f;
		var bitShift = is16Bit ? 15 : 7;
		var bitMask = is16Bit ? 0x7fff : 0x7f;

		// ScaleOffsetTableEntries holds 4 nibbles: one per quaternion component (x=0, y=1, z=2, w=3).
		Span<float> scales = stackalloc float[4];
		Span<float> offsets = stackalloc float[4];
		for ( var c = 0; c < 4; c++ )
		{
			var nib = ( entries >> ( c * 4 ) ) & 0xf;
			scales[c] = QuatScales[nib] / maxVal;
			offsets[c] = QuatOffsets[nib];
		}

		var knotScale = 1f / oneOverKnotScale;
		var knots = new float[knotCount];
		var controls = new Vector4[knotCount];

		for ( var i = 0; i < knotCount; i++ )
		{
			var rawKnot = is16Bit ? file.ReadUShort( kcArr + i * elemSize ) : file.ReadByte( kcArr + i * elemSize );
			knots[i] = rawKnot * knotScale;
		}

		var ctrlBase = kcArr + knotCount * elemSize;
		for ( var i = 0; i < knotCount; i++ )
		{
			var at = ctrlBase + i * 3 * elemSize;
			int a = is16Bit ? file.ReadUShort( at ) : file.ReadByte( at );
			int b = is16Bit ? file.ReadUShort( at + elemSize ) : file.ReadByte( at + elemSize );
			int c = is16Bit ? file.ReadUShort( at + elemSize * 2 ) : file.ReadByte( at + elemSize * 2 );

			var sign = ( a >> bitShift ) != 0;
			var selector = ( ( b >> bitShift ) << 1 ) | ( c >> bitShift );

			int i0 = ( selector + 1 ) & 3;
			int i1 = ( selector + 2 ) & 3;
			int i2 = ( selector + 3 ) & 3;

			var v0 = ( a & bitMask ) * scales[i0] + offsets[i0];
			var v1 = ( b & bitMask ) * scales[i1] + offsets[i1];
			var v2 = ( c & bitMask ) * scales[i2] + offsets[i2];

			var missing = MathF.Sqrt( MathF.Max( 0f, 1f - v0 * v0 - v1 * v1 - v2 * v2 ) );
			if ( sign )
				missing = -missing;

			controls[i] = selector switch
			{
				0 => new Vector4( missing, v0, v1, v2 ),
				1 => new Vector4( v2, missing, v0, v1 ),
				2 => new Vector4( v1, v2, missing, v0 ),
				_ => new Vector4( v0, v1, v2, missing )
			};
		}

		EnsureNeighborhood( controls );
		return new Curve4( false, degree, knots, controls );
	}

	/// <summary>Ensures adjacent quaternion control points lie in the same hemisphere before B-spline blending.</summary>
	static void EnsureNeighborhood( Vector4[] controls )
	{
		for ( var i = 1; i < controls.Length; i++ )
		{
			var prev = controls[i - 1];
			var cur = controls[i];
			if ( prev.x * cur.x + prev.y * cur.y + prev.z * cur.z + prev.w * cur.w < 0f )
				controls[i] = -cur;
		}
	}

	/// <summary>Finds the first knot index <c>k</c> such that <c>knots[k] &gt; t</c> (Granny B-spline convention).</summary>
	static int FindKnotSpan( float[] knots, float t )
	{
		var n = knots.Length;
		if ( t <= knots[0] )
			return 0;
		if ( t >= knots[n - 1] )
			return n - 1;

		int lo = 0, hi = n - 1;
		while ( lo < hi )
		{
			var mid = ( lo + hi ) >> 1;
			if ( knots[mid] <= t )
				lo = mid + 1;
			else
				hi = mid;
		}
		return lo;
	}

	static Vector3 EvaluateBSpline3( float[] knots, Vector3[] controls, int degree, float t )
	{
		if ( t <= knots[0] )
			return controls[0];
		if ( t >= knots[^1] )
			return controls[^1];

		var d = Math.Clamp( degree, 0, Math.Min( 3, knots.Length - 1 ) );
		var k = FindKnotSpan( knots, t );
		if ( d == 0 )
			return controls[k];

		Span<float> basis = stackalloc float[4];
		ComputeBasis( knots, k, d, t, basis );

		var sum = Vector3.Zero;
		var weightSum = 0f;
		for ( var i = 0; i <= d; i++ )
		{
			var idx = Math.Clamp( k - d + i, 0, controls.Length - 1 );
			sum += controls[idx] * basis[i];
			weightSum += basis[i];
		}
		return weightSum > 1e-5f ? sum / weightSum : controls[k];
	}

	static Vector4 EvaluateBSpline4( float[] knots, Vector4[] controls, int degree, float t )
	{
		if ( t <= knots[0] )
			return controls[0];
		if ( t >= knots[^1] )
			return controls[^1];

		var d = Math.Clamp( degree, 0, Math.Min( 3, knots.Length - 1 ) );
		var k = FindKnotSpan( knots, t );
		if ( d == 0 )
			return controls[k];

		Span<float> basis = stackalloc float[4];
		ComputeBasis( knots, k, d, t, basis );

		var sum = Vector4.Zero;
		var weightSum = 0f;
		for ( var i = 0; i <= d; i++ )
		{
			var idx = Math.Clamp( k - d + i, 0, controls.Length - 1 );
			sum += controls[idx] * basis[i];
			weightSum += basis[i];
		}
		return weightSum > 1e-5f ? sum : controls[k];
	}

	/// <summary>Cox-de Boor non-uniform B-spline basis functions for Granny knot span <c>knots[k-1] &lt;= t &lt; knots[k]</c>.</summary>
	static void ComputeBasis( float[] knots, int k, int d, float t, Span<float> basis )
	{
		Span<float> left = stackalloc float[4];
		Span<float> right = stackalloc float[4];
		basis[0] = 1f;

		for ( var j = 1; j <= d; j++ )
		{
			var kLeft = Math.Clamp( k - j, 0, knots.Length - 1 );
			var kRight = Math.Clamp( k + j - 1, 0, knots.Length - 1 );
			left[j] = t - knots[kLeft];
			right[j] = knots[kRight] - t;

			var saved = 0f;
			for ( var r = 0; r < j; r++ )
			{
				var denom = right[r + 1] + left[j - r];
				var temp = denom > 1e-8f ? basis[r] / denom : 0f;
				basis[r] = saved + right[r + 1] * temp;
				saved = left[j - r] * temp;
			}
			basis[j] = saved;
		}
	}

	static float DecodeTruncFloat( ushort bits ) => BitConverter.Int32BitsToSingle( bits << 16 );
	static Vector3 ToBox( Vector3 v ) => new( v.z, v.x, v.y );
	static Vector3 ReadVec3( Gr2File file, int addr ) => new( file.ReadFloat( addr ), file.ReadFloat( addr + 4 ), file.ReadFloat( addr + 8 ) );
	static Vector4 ReadVec4( Gr2File file, int addr ) => new( file.ReadFloat( addr ), file.ReadFloat( addr + 4 ), file.ReadFloat( addr + 8 ), file.ReadFloat( addr + 12 ) );
}
