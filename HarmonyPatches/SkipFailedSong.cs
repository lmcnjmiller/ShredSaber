using System;
using IPA.Utilities;
using ShredSaber.GameLogic;
using SiraUtil.Affinity;
using Zenject;

namespace ShredSaber.HarmonyPatches {
	/*
	 * When the player fails (energy reaches 0) the base game ends the level - and with it the session.
	 * If skipping failed songs is enabled, the current song gets skipped to the next one using the
	 * regular song transition instead. If there is no song to switch to, the fail is handled as
	 * usual and the session ends.
	 */
	class SkipFailedSong : IAffinity {
		static readonly FieldAccessor<StandardLevelGameplayManager, GameEnergyCounter>.Accessor GETTER_gameEnergyCounter =
			FieldAccessor<StandardLevelGameplayManager, GameEnergyCounter>.GetAccessor("_gameEnergyCounter");

		// The energy / latch fields are private, so the publicizer alone doesnt allow writing them
		static readonly FieldAccessor<GameEnergyCounter, float>.Accessor SETTER_energy =
			FieldAccessor<GameEnergyCounter, float>.GetAccessor("<energy>k__BackingField");
		static readonly FieldAccessor<GameEnergyCounter, bool>.Accessor SETTER_didReach0Energy =
			FieldAccessor<GameEnergyCounter, bool>.GetAccessor("_didReach0Energy");
		static readonly FieldAccessor<GameEnergyCounter, Action<float>>.Accessor GETTER_energyDidChange =
			FieldAccessor<GameEnergyCounter, Action<float>>.GetAccessor("gameEnergyDidChangeEvent");

		[Inject] readonly QueueProcessor queueProcessor = null;
		[Inject] readonly BeatmapSwitcher beatmapSwitcher = null;

		[AffinityPatch(typeof(StandardLevelGameplayManager), nameof(StandardLevelGameplayManager.HandleGameEnergyDidReach0))]
		[AffinityPrefix]
		bool Prefix(StandardLevelGameplayManager __instance) {
			var energyCounter = GETTER_gameEnergyCounter(ref __instance);

			if(energyCounter == null)
				return true;

			if(!Config.Instance.skip_failed_song) {
				// The fail ends the session - still remember the song for the performance data,
				// unless a transition is in progress (unclear which song the fail belongs to)
				if(!beatmapSwitcher.isSwitching)
					queueProcessor.RecordCurrentSongFailed();

				return true;
			}

			// A song switch is already in progress (e.g. the song just ended normally), it will take over anyway
			if(beatmapSwitcher.isSwitching) {
				// The fail still counts for the performance data - the song that is transitioning
				// in / playing right now is the one that got failed
				queueProcessor.RecordCurrentSongFailed();
				ResetEnergy(energyCounter);
				return false;
			}

			if(!queueProcessor.TrySkipCurrentSong())
				return true;

			ResetEnergy(energyCounter);
			return false;
		}

		static void ResetEnergy(GameEnergyCounter energyCounter) {
			// The energy the level would have started with
			var newEnergy = energyCounter.energyType == GameplayModifiers.EnergyType.Battery ? 1f : 0.5f;

			SETTER_energy(ref energyCounter) = newEnergy;
			// Let the game detect a new fail
			SETTER_didReach0Energy(ref energyCounter) = false;
			// Let UI etc. know about the energy reset
			GETTER_energyDidChange(ref energyCounter)?.Invoke(newEnergy);
		}
	}
}