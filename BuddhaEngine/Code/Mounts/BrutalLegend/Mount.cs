using System;

namespace BuddhaEngine.BrutalLegend;

/// <summary>
/// Mounting implementation for Brütal Legend (Steam app 225260).
/// </summary>
public sealed class Mount : BuddhaGameMount
{
	internal static Mount Current { get; private set; }

	public override string Ident => "brutal_legend";
	public override string Title => "Brütal Legend";
	public override long AppId => 225260;

	protected override bool IsVoiceBank( string rel ) =>
		rel.Equals( "BrutalLegend_USEnglish/USEnglish_Streaming.fsb", StringComparison.OrdinalIgnoreCase );

	protected override IReadOnlyList<string> LoadVoiceNames( string rel ) =>
		ParseWavebankWavNames( "audio/soundbanks/brutallegend_usenglish/usenglish_streaming_win" );

	protected override void OnMounting()
	{
		Current = this;
	}

	protected override void RegisterExtraLevelEntries( MountContext context, BudhaEntry levelEntry )
	{
		if ( !levelEntry.FullPath.Equals( "worlds/continent3/continent3", StringComparison.OrdinalIgnoreCase ) )
			return;

		context.Add( ResourceType.Scene, "worlds/continent3/bladehenge", new BuddhaMap( levelEntry, new TileRegion( -5, -1, -5, -1 ) ) );
		context.Add( ResourceType.Scene, "worlds/continent3/pleasure_tower", new BuddhaMap( levelEntry, new TileRegion( -2, 2, -7, -3 ) ) );
		context.Add( ResourceType.Scene, "worlds/continent3/temple_of_ormagoden", new BuddhaMap( levelEntry, new TileRegion( -7, -3, 2, 6 ) ) );
		context.Add( ResourceType.Scene, "worlds/continent3/dry_ice_mines", new BuddhaMap( levelEntry, new TileRegion( 1, 5, -6, -2 ) ) );
		context.Add( ResourceType.Scene, "worlds/continent3/sea_of_black_tears", new BuddhaMap( levelEntry, new TileRegion( 1, 5, -5, -1 ) ) );
		context.Add( ResourceType.Scene, "worlds/continent3/jungle", new BuddhaMap( levelEntry, new TileRegion( 0, 4, -8, -4 ) ) );
	}

	protected override void RegisterGameAssets( MountContext context )
	{
		RegisterNpcs( context );
		RegisterVehicles( context );
	}

	void RegisterNpcs( MountContext context )
	{
		foreach ( var def in BrutalNpcCatalog.All )
		{
			if ( !HasFile( def.ModelPath, "mesh" ) )
				continue;

			var loader = new BrutalNpcPrefab( def );
			loader.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, $"entities/npcs/{def.Id}.prefab", loader );
		}
	}

	void RegisterVehicles( MountContext context )
	{
		foreach ( var def in BrutalVehicleCatalog.All )
		{
			if ( !HasFile( def.ModelPath, "mesh" ) )
				continue;

			var loader = new BrutalVehiclePrefab( def );
			loader.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, $"entities/vehicles/{def.Id}.prefab", loader );
		}
	}

	protected override void Shutdown()
	{
		if ( Current == this )
			Current = null;

		base.Shutdown();
	}
}
