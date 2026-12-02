using System;
using System.Globalization;
using System.Text;

namespace BrutalLegend;

/// <summary>
/// Loads a Brütal Legend <c>Material</c> entry into an s&amp;box <see cref="Material"/>.
/// Shared by standalone <see cref="ResourceType.Material"/> assets and <see cref="BrutalModel"/>.
/// </summary>
public sealed class BrutalMaterial( BudhaEntry entry ) : ResourceLoader<BrutalLegendMount>
{
	static readonly char[] AnySemiBrace = [ ';', '}', ']' ];

	protected override object Load()
	{
		return Host.GetOrLoadMaterial( entry.FullPath )
			?? BuildMaterial( Host, entry.FullPath, entry );
	}

	internal static Material BuildMaterial( BrutalLegendMount host, string matName, BudhaEntry matEntry )
	{
		string matLower = matName?.ToLowerInvariant() ?? "";
		Texture diffuse = null, normal = null, gloss = null, hairRamp = null;
		bool normalDxt5 = false;
		bool hasDiffuse = false;
		Vector3 diffuseColor = Vector3.One;
		Vector3 envColor = Vector3.One;
		float envIntensity = 0f;
		float roughness = 0.5f, metalness = 0f, emission = 0f, opacity = 1f, alphaTest = 0f, edgeFade = 0f;
		float diffuseTiling = 1f, normalTiling = 1f, normalScale = 1f, glossTiling = 1f;
		bool normalUseAlpha = false;
		string shaderPath = "shaders/brutal.shader";
		Vector3 hairColor = new( 0.35f, 0.30f, 0.25f );

		if ( matEntry is not null )
		{
			var text = Encoding.ASCII.GetString( matEntry.GetData() );
			string shaderName = ParseRef( text, "ShaderName" ) ?? "";
			string blendMode = ParseRef( text, "BlendMode" ) ?? "";

			diffuse = host.GetOrLoadTexture( ParseRef( text, "DiffuseTexture" ) );
			hasDiffuse = diffuse is not null;
			diffuse ??= host.GetOrLoadTexture( ParseRef( text, "Layer1Texture" ) );
			diffuseColor = ParseVec3( text, "DiffuseColor", Vector3.One );
			envColor = ParseVec3( text, "EnvironmentMapColor", Vector3.One );

			var normalName = ParseRef( text, "Normal1Texture" );
			normal = host.GetOrLoadTexture( normalName );
			normalDxt5 = IsDxt5( host, normalName );
			gloss = host.GetOrLoadTexture( ParseRef( text, "GlossTexture" ) );
			roughness = ParseFloat( text, "Roughness", 0.5f );
			emission = ParseFloat( text, "Incandescence", 0f );
			float transparency = ParseFloat( text, "Transparency", 1f );
			envIntensity = ParseFloat( text, "EnvironmentMapIntensity", 0f );
			diffuseTiling = MathF.Max( ParseFloat( text, "DiffuseTiling", 1f ), 0.01f );
			normalTiling = MathF.Max( ParseFloat( text, "Normal1Tiling", 1f ), 0.01f );
			normalScale = Math.Clamp( ParseFloat( text, "Normal1Scale", 1f ), 0f, 2f );
			glossTiling = MathF.Max( ParseFloat( text, "GlossTiling", 1f ), 0.01f );
			normalUseAlpha = ParseFloat( text, "Normal1UseLayerAlpha", 0f ) > 0.5f;

			// Tiled micro-detail normal maps (e.g. skin_norm at 7x) are blended subtly in Buddha.
			if ( normalTiling > 2f && normalName is not null && normalName.Contains( "details/", StringComparison.OrdinalIgnoreCase ) )
				normalScale *= 0.35f;

			// 0. Volumetric light cones / beams (RenderLight in Buddha engine).
			if ( shaderName.Equals( "RenderLight", StringComparison.OrdinalIgnoreCase ) )
			{
				shaderPath = "shaders/brutal_additive.shader";
				normal = null;
				gloss = null;
				metalness = 0.0f;
				roughness = 0.0f;
				emission = 0.0f;
				opacity = Math.Clamp( transparency * 0.45f, 0.08f, 0.55f );
				alphaTest = 0.0f;
				edgeFade = 1.0f;
			}
			// 1. Additive materials (eye cornea/reflection layers): blend, no depth write.
			else if ( blendMode.Equals( "kBLEND_Additive", StringComparison.OrdinalIgnoreCase ) )
			{
				shaderPath = "shaders/brutal_additive.shader";
				diffuse = host.GetOrLoadTexture( ParseRef( text, "EnvironmentMapTexture" ) )
					?? host.GetOrLoadTexture( ParseRef( text, "IncandescenceTexture" ) )
					?? host.GetOrLoadTexture( ParseRef( text, "DiffuseTexture" ) );
				normal = null;
				gloss = null;
				metalness = 0.0f;
				roughness = 0.0f;
				emission = 0.0f;
				float additiveOpacity = envIntensity > 0f ? envIntensity : 0.35f;
				opacity = diffuse is not null ? Math.Clamp( additiveOpacity, 0.05f, 1.0f ) : 0.0f;
				alphaTest = 0.0f;
			}
			// 2. Hair materials (RenderHair in Buddha engine).
			else if ( shaderName.Equals( "RenderHair", StringComparison.OrdinalIgnoreCase )
				|| matLower.Contains( "hair" ) || matLower.Contains( "hairsheet" ) )
			{
				shaderPath = "shaders/brutal_hair.shader";
				gloss = null;
				metalness = 0.0f;
				roughness = 0.80f;
				hairColor = ParseVec3( text, "DiffuseColor", new Vector3( 0.35f, 0.30f, 0.25f ) );
				hairRamp = host.GetOrLoadTexture( ParseRef( text, "Ramp1Texture" ) );
				alphaTest = matLower.Contains( "hairsheet" ) ? 0.01f : 0.0f;
			}
			// 3. Translucent materials (kBLEND_Alpha: veils, glass, etc.).
			else if ( blendMode.Equals( "kBLEND_Alpha", StringComparison.OrdinalIgnoreCase )
				|| transparency < 0.95f
				|| matLower.Contains( "veil" )
				|| matLower.Contains( "glass" )
				|| matLower.Contains( "trans" ) )
			{
				shaderPath = "shaders/brutal_translucent.shader";
				opacity = transparency < 0.95f ? transparency : 0.8f;
				metalness = 0.0f;
			}
			// 4. Binary alpha cutout materials (kBLEND_BinaryAlpha: grass, foliage, lace, aprons, chainlink).
			else if ( blendMode.Equals( "kBLEND_BinaryAlpha", StringComparison.OrdinalIgnoreCase )
				|| matLower.Contains( "cutout" )
				|| matLower.Contains( "apron" )
				|| matLower.Contains( "lace" ) )
			{
				shaderPath = "shaders/brutal.shader";
				bool isFoliage = matLower.Contains( "grass" ) || matLower.Contains( "leaf" ) || matLower.Contains( "leaves" )
					|| matLower.Contains( "foliage" ) || matLower.Contains( "branch" ) || matLower.Contains( "shrub" )
					|| matLower.Contains( "ambientmeshes" );
				alphaTest = isFoliage ? 0.55f : 0.40f;
				metalness = 0.0f;
				roughness = isFoliage ? 0.88f : Math.Clamp( roughness, 0.45f, 0.90f );
			}
			// 5. Standard opaque materials (metals vs dielectrics).
			else
			{
				bool isNamedMetal = matLower.Contains( "chrome" )
					|| matLower.Contains( "metal" )
					|| matLower.Contains( "axemetal" )
					|| matLower.Contains( "buckle" )
					|| matLower.Contains( "zipper" )
					|| matLower.Contains( "button" )
					|| matLower.Contains( "strings" )
					|| matLower.Contains( "lighter" );

				if ( isNamedMetal || envIntensity >= 0.4f )
				{
					metalness = isNamedMetal ? 1.0f : Math.Clamp( envIntensity, 0.5f, 1.0f );
					roughness = Math.Clamp( roughness, 0.04f, 0.25f );

					var metalTint = envColor.LengthSquared > 0.01f ? envColor * 0.88f : new Vector3( 0.82f, 0.84f, 0.88f );
					if ( !hasDiffuse )
					{
						diffuse = null;
						diffuseColor = metalTint;
					}
					else if ( MathF.Max( diffuseColor.x, MathF.Max( diffuseColor.y, diffuseColor.z ) ) < 0.35f )
					{
						diffuseColor = metalTint;
					}
				}
				else if ( envIntensity > 0.05f )
				{
					metalness = Math.Clamp( envIntensity * 0.8f, 0.0f, 0.45f );
					roughness = Math.Clamp( roughness, 0.18f, 0.65f );
				}
				else
				{
					metalness = 0.0f;
					roughness = Math.Clamp( roughness, 0.30f, 0.85f );
				}
			}
		}

		Material material;
		try
		{
			material = Material.Create( $"brutal/{matName ?? "default"}", shaderPath );
		}
		catch
		{
			return Material.Load( "materials/dev/reflectivity_30.vmat" );
		}

		if ( material is null )
			return Material.Load( "materials/dev/reflectivity_30.vmat" );

		material.Set( "g_tColor", diffuse ?? Texture.White );
		if ( normal is not null ) material.Set( "g_tNormal", normal );
		if ( gloss is not null ) material.Set( "g_tGloss", gloss );
		material.Set( "g_flRoughness", roughness );
		material.Set( "g_flMetalness", metalness );
		material.Set( "g_flEmission", emission );
		material.Set( "g_flOpacity", opacity );
		material.Set( "g_flAlphaTest", alphaTest );
		material.Set( "g_vColorTint", diffuseColor );
		material.Set( "g_flHasNormal", normal is not null ? 1f : 0f );
		material.Set( "g_bDxt5nm", normalDxt5 ? 1f : 0f );
		material.Set( "g_flHasGloss", gloss is not null ? 1f : 0f );
		material.Set( "g_flDiffuseTiling", diffuseTiling );
		material.Set( "g_flNormalTiling", normalTiling );
		material.Set( "g_flNormalScale", normalScale );
		material.Set( "g_flGlossTiling", glossTiling );
		material.Set( "g_flNormalUseAlpha", normalUseAlpha ? 1f : 0f );
		material.Set( "g_flEdgeFade", edgeFade );
		if ( shaderPath == "shaders/brutal_hair.shader" )
		{
			material.Set( "g_vHairColor", hairColor );
			material.Set( "g_flAlphaTest", alphaTest );
			material.Set( "g_tRamp", hairRamp ?? Texture.White );
		}
		return material;
	}

	internal static bool IsDxt5( BrutalLegendMount host, string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return false;
		var e = host.GetFile( name, "Texture" );
		if ( e is null ) return false;
		try
		{
			var d = e.GetData();
			for ( int i = 0; i + 128 <= d.Length; i++ )
			{
				if ( d[i] == 0x44 && d[i + 1] == 0x44 && d[i + 2] == 0x53 && d[i + 3] == 0x20 )
					return d[i + 84] == (byte)'D' && d[i + 85] == (byte)'X'
						&& d[i + 86] == (byte)'T' && d[i + 87] == (byte)'5';
			}
		}
		catch { }
		return false;
	}

	static float ParseFloat( string text, string key, float def )
	{
		var s = ParseRef( text, key )?.Trim();
		if ( string.IsNullOrEmpty( s ) ) return def;
		return float.TryParse( s, NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) ? f : def;
	}

	static Vector3 ParseVec3( string text, string key, Vector3 def )
	{
		var s = ParseRef( text, key )?.Trim().Trim( '<', '>' );
		if ( string.IsNullOrEmpty( s ) ) return def;
		var p = s.Split( ',' );
		if ( p.Length < 3 ) return def;
		var ci = CultureInfo.InvariantCulture;
		if ( float.TryParse( p[0].Trim(), NumberStyles.Float, ci, out var x )
			&& float.TryParse( p[1].Trim(), NumberStyles.Float, ci, out var y )
			&& float.TryParse( p[2].Trim(), NumberStyles.Float, ci, out var z ) )
			return new Vector3( x, y, z );
		return def;
	}

	/// <summary>Extracts a <c>Key=@value</c> (or <c>Key=value</c>) field from a Buddha text resource.</summary>
	internal static string ParseRef( string text, string key )
	{
		int i = 0;
		while ( true )
		{
			i = text.IndexOf( key + "=", i, StringComparison.OrdinalIgnoreCase );
			if ( i < 0 ) return null;
			if ( i == 0 || text[i - 1] == ';' || text[i - 1] == '{' || text[i - 1] == '[' )
				break;
			i += key.Length;
		}
		i += key.Length + 1;
		int end = text.IndexOfAny( AnySemiBrace, i );
		if ( end < 0 ) end = text.Length;
		var v = text[i..end].Trim();
		return v.StartsWith( '@' ) ? v[1..] : v;
	}
}
