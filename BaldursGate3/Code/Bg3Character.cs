using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BaldursGate3.Formats;

namespace BaldursGate3;

/// <summary>
/// Assembles a complete Baldur's Gate 3 NPC from BG3's <c>CharacterVisualBank</c> (body, head, hair,
/// beard, horns, and armor slots) with automatic bone-merging, native s&amp;box bodygroup hiding,
/// and per-character hair/preset color overrides.
/// </summary>
[Title( "BG3 Character" )]
[Category( "Baldur's Gate 3" )]
public sealed class Bg3Character : Component
{
	/// <summary>
	/// CharacterVisual name, GUID, or search query (e.g. <c>ORIGIN_Gale</c>, <c>ORIGIN_Wyll</c>,
	/// <c>ORIGIN_Astarion</c>, <c>ORIGIN_Laezel</c>, <c>ORIGIN_Karlach</c>, <c>S_Player_ShadowHeart</c>).
	/// </summary>
	[Property] public string CharacterName { get; set; } = "ORIGIN_Gale";

	/// <summary>Optional animation substring to play on the assembled character (e.g. <c>Idle</c>, <c>Walk</c>).</summary>
	[Property] public string DefaultAnimation { get; set; } = "Idle";

	[Button( "Assemble Character" )]
	public void Assemble()
	{
		if ( string.IsNullOrWhiteSpace( CharacterName ) )
			return;

		var mount = Sandbox.Mounting.Directory.Get( "bg3" ) as GameMount;
		if ( mount is null )
		{
			Log.Warning( "[bg3] Baldur's Gate 3 mount is not active." );
			return;
		}

		var bank = mount.EnsureContentBank();
		var cv = FindCharacterVisual( bank, CharacterName );
		if ( cv is null )
		{
			Log.Warning( $"[bg3] No CharacterVisual found matching '{CharacterName}'." );
			return;
		}

		AssembleFromDef( mount, bank, cv );
	}

	/// <summary>Spawns a complete BG3 NPC GameObject at the given world transform.</summary>
	public static GameObject Spawn( Scene scene, string characterQuery, Vector3 position, Rotation rotation )
	{
		var go = scene.CreateObject();
		go.Name = characterQuery;
		go.WorldPosition = position;
		go.WorldRotation = rotation;

		var comp = go.Components.Create<Bg3Character>();
		comp.CharacterName = characterQuery;
		comp.Assemble();
		return go;
	}

	internal static ContentBank.CharacterVisualDef FindCharacterVisual( ContentBank bank, string query )
	{
		if ( bank.CharacterVisuals.TryGetValue( query, out var byId ) )
			return byId;

		if ( bank.CharacterVisualsByName.TryGetValue( query, out var byName ) )
			return byName;

		static bool IsUtilityVariant( string n ) =>
			n.Contains( "Portrait", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "Headless", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "Placeholder", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "Hidden_Race", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "Shirtless", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "CINE_", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "TEMP_", StringComparison.OrdinalIgnoreCase );

		return bank.CharacterVisuals.Values
			.Where( c => !string.IsNullOrEmpty( c.Name ) && c.Name.Contains( query, StringComparison.OrdinalIgnoreCase ) && c.Slots.Count > 0 )
			.OrderBy( c => IsUtilityVariant( c.Name ) ? 1 : 0 )
			.ThenBy( c => c.Name.StartsWith( query, StringComparison.OrdinalIgnoreCase ) ? 0 : 1 )
			.ThenBy( c => c.Name.Length )
			.FirstOrDefault();
	}

	void AssembleFromDef( GameMount mount, ContentBank bank, ContentBank.CharacterVisualDef cv )
	{
		// Clear any previously spawned slot children.
		foreach ( var child in GameObject.Children.ToArray() )
			child.Destroy();

		// Merge MaterialPreset parameters underneath direct MaterialOverrides.
		var vectors = new Dictionary<string, Vector3>( StringComparer.OrdinalIgnoreCase );
		var scalars = new Dictionary<string, float>( StringComparer.OrdinalIgnoreCase );
		foreach ( var presetId in cv.PresetIds )
		{
			if ( bank.MaterialPresets.TryGetValue( presetId, out var preset ) )
			{
				foreach ( var (k, v) in preset.Vectors )
					vectors[k] = v;
				foreach ( var (k, v) in preset.Scalars )
					scalars[k] = v;
			}
		}
		foreach ( var (k, v) in cv.Vectors )
			vectors[k] = v;
		foreach ( var (k, v) in cv.Scalars )
			scalars[k] = v;

		// Resolve base body GR2: BodySetVisual -> BaseVisual -> first NKD_Body slot.
		string bodyPath = null;
		if ( !string.IsNullOrEmpty( cv.BodySetVisual ) && bank.VisualsById.TryGetValue( cv.BodySetVisual, out var bsPath ) )
			bodyPath = bsPath;
		else if ( !string.IsNullOrEmpty( cv.BaseVisual ) && bank.VisualsById.TryGetValue( cv.BaseVisual, out var bvPath ) )
			bodyPath = bvPath;

		var slotPaths = new List<(string Slot, string Path)>();
		foreach ( var slot in cv.Slots )
		{
			if ( slot.Slot.Equals( "Private Parts", StringComparison.OrdinalIgnoreCase )
				|| slot.Slot.Equals( "Underwear", StringComparison.OrdinalIgnoreCase ) )
				continue;

			if ( !bank.VisualsById.TryGetValue( slot.VisualResource, out var path ) )
				continue;

			if ( bodyPath is null && path.Contains( "_NKD_Body", StringComparison.OrdinalIgnoreCase ) )
			{
				bodyPath = path;
				continue;
			}

			if ( !string.Equals( path, bodyPath, StringComparison.OrdinalIgnoreCase ) )
				slotPaths.Add( (slot.Slot, path) );
		}

		// If BodySetVisual wasn't a direct VisualBank GUID (some characters use a separate BodySet), pick first Body/NKD slot as root.
		if ( bodyPath is null && slotPaths.Count > 0 )
		{
			var bodyIdx = slotPaths.FindIndex( s => s.Slot.Equals( "Body", StringComparison.OrdinalIgnoreCase ) );
			if ( bodyIdx < 0 ) bodyIdx = 0;
			bodyPath = slotPaths[bodyIdx].Path;
			slotPaths.RemoveAt( bodyIdx );
		}

		if ( bodyPath is null )
		{
			Log.Warning( $"[bg3] CharacterVisual '{cv.Name}' has no resolvable base body visual." );
			return;
		}

		var bodyModel = BuildModel( mount, bodyPath, withAnimations: true, vectors, scalars );
		var bodyRenderer = GameObject.Components.GetOrCreate<SkinnedModelRenderer>();
		bodyRenderer.Model = bodyModel;
		bodyRenderer.UseAnimGraph = false;

		Vector3? bodyHeadPos = null;
		if ( bodyModel?.Bones.GetBone( "Head_M" ) is { } headBone )
			bodyHeadPos = bodyModel.GetBoneTransform( headBone.Index ).Position;

		PlayDefaultAnimation( bodyRenderer );

		bool hasBodyArmor = false, hasFootwear = false, hasGloves = false, hasPants = false, hasSleeves = false;

		foreach ( var (slot, path) in slotPaths )
		{
			// Retarget universal hair/beard/headwear meshes authored on a different Head_M bind height (e.g. Orin, Lae'zel).
			var isHeadAttachment = slot.Equals( "Hair", StringComparison.OrdinalIgnoreCase )
				|| slot.Equals( "Beard", StringComparison.OrdinalIgnoreCase )
				|| slot.Equals( "Headwear", StringComparison.OrdinalIgnoreCase )
				|| slot.Equals( "Horns", StringComparison.OrdinalIgnoreCase );

			var partModel = BuildModel( mount, path, withAnimations: false, vectors, scalars, isHeadAttachment ? bodyHeadPos : null );
			if ( partModel is null )
				continue;

			var child = Scene.CreateObject();
			child.Parent = GameObject;
			child.Name = $"{slot}_{Path.GetFileNameWithoutExtension( path )}";
			child.LocalPosition = Vector3.Zero;
			child.LocalRotation = Rotation.Identity;

			var mr = child.Components.Create<SkinnedModelRenderer>();
			mr.Model = partModel;
			mr.BoneMergeTarget = bodyRenderer;

			var file = Path.GetFileName( path );
			if ( slot.Equals( "Body", StringComparison.OrdinalIgnoreCase ) && ( file.Contains( "_ARM_", StringComparison.OrdinalIgnoreCase ) || file.Contains( "_CLT_", StringComparison.OrdinalIgnoreCase ) ) )
			{
				hasBodyArmor = true;
				if ( file.Contains( "Pants", StringComparison.OrdinalIgnoreCase ) || file.Contains( "Robe", StringComparison.OrdinalIgnoreCase ) )
					hasPants = true;
				if ( file.Contains( "Sleeve", StringComparison.OrdinalIgnoreCase ) || file.Contains( "Shirt", StringComparison.OrdinalIgnoreCase ) || file.Contains( "Robe", StringComparison.OrdinalIgnoreCase ) )
					hasSleeves = true;
			}
			else if ( slot.Equals( "Footwear", StringComparison.OrdinalIgnoreCase ) || file.Contains( "Footwear", StringComparison.OrdinalIgnoreCase ) || file.Contains( "Boot", StringComparison.OrdinalIgnoreCase ) )
			{
				hasFootwear = true;
			}
			else if ( slot.Equals( "Gloves", StringComparison.OrdinalIgnoreCase ) || file.Contains( "Glove", StringComparison.OrdinalIgnoreCase ) )
			{
				hasGloves = true;
			}
		}

		// Automatically hide covered bodygroups on _NKD_Body meshes so clothing never clips.
		if ( hasBodyArmor )
		{
			bodyRenderer.SetBodyGroup( "Torso", 1 );
			bodyRenderer.SetBodyGroup( "Shoulders", 1 );
		}
		if ( hasSleeves )
		{
			bodyRenderer.SetBodyGroup( "UpperArms", 1 );
			bodyRenderer.SetBodyGroup( "Forearms", 1 );
		}
		if ( hasGloves )
		{
			bodyRenderer.SetBodyGroup( "Forearms", 1 );
		}
		if ( hasPants || hasBodyArmor )
		{
			bodyRenderer.SetBodyGroup( "Legs", 1 );
		}
		if ( hasFootwear )
		{
			bodyRenderer.SetBodyGroup( "Calves", 1 );
			bodyRenderer.SetBodyGroup( "Feet", 1 );
		}

		Log.Info( $"[bg3] Assembled '{cv.Name}' (body={Path.GetFileName( bodyPath )}, slots={slotPaths.Count}, presets={cv.PresetIds.Count}, vecs={vectors.Count})." );
	}

	static Model BuildModel( GameMount mount, string pakPath, bool withAnimations, IReadOnlyDictionary<string, Vector3> vectorOverrides, IReadOnlyDictionary<string, float> scalarOverrides, Vector3? alignHeadTo = null )
	{
		var data = mount.ReadFile( pakPath );
		if ( data is null )
			return null;

		var anims = withAnimations ? mount.ResolveAnimations( pakPath ) : null;
		return Gr2Model.Build( data, pakPath, ( meshName, idx ) => mount.ResolveMaterial( pakPath, meshName, idx, vectorOverrides, scalarOverrides ), anims, alignHeadTo );
	}

	void PlayDefaultAnimation( SkinnedModelRenderer renderer )
	{
		var mdl = renderer.Model;
		if ( mdl is null || mdl.AnimationCount == 0 )
			return;

		string picked = null;
		if ( !string.IsNullOrEmpty( DefaultAnimation ) )
		{
			for ( var i = 0; i < mdl.AnimationCount; i++ )
			{
				var n = mdl.GetAnimationName( i );
				if ( n.Contains( DefaultAnimation, StringComparison.OrdinalIgnoreCase ) || n.Contains( "Still", StringComparison.OrdinalIgnoreCase ) )
				{
					picked = n;
					break;
				}
			}
		}

		picked ??= mdl.GetAnimationName( 0 );
		renderer.Sequence.Name = picked;
		renderer.Sequence.Looping = true;
		renderer.Sequence.Time = 0.2f;
	}

	static Color LinearToSrgbColor( Vector3 linear )
	{
		static float ToSrgb( float c ) => c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow( Math.Clamp( c, 0f, 1f ), 1f / 2.4f ) - 0.055f;
		return new Color( ToSrgb( linear.x ), ToSrgb( linear.y ), ToSrgb( linear.z ), 1f );
	}
}
