using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using HarmonyLib;
using UnityEngine;
using Zenject;

namespace ShredSaber.GameLogic {
	interface UnifiedAudioSource {
		public float songTime { get; }
		bool isValid { get; }

		public void Pause();
		public void Resume();
	}

	class UnifiedATSC : UnifiedAudioSource {
		AudioTimeSyncController audioTimeSyncController;
		AudioSource audioSource;

		public UnifiedATSC(AudioTimeSyncController audioTimeSyncController, AudioTimeWrapper audioTimeWrapper) {
			this.audioTimeSyncController = audioTimeSyncController;
			audioSource = audioTimeSyncController._audioSource;

			// Loop the (silent) session clip: the audio clock has to keep running past the clip's end
			// so the currently playing song can finish - the session end is deferred until then
			// (see LetCurrentSongFinish)
			audioSource.loop = true;

			audioTimeWrapper.SetAudioSource(this);
		}

		public bool isValid => audioTimeSyncController != null;

		public float songTime => audioTimeSyncController.songTime;


		public void Pause() => audioSource.Pause();
		public void Resume() => audioSource.Play();
	}

	class AudioTimeWrapper {
		UnifiedAudioSource unifiedAudioSource;

		public AudioTimeWrapper(GameplayCoreSceneSetupData sceneSetupData) {
			songLength = sceneSetupData.songAudioClip.length;
		}

		public void SetAudioSource(UnifiedAudioSource source) {
			unifiedAudioSource = source;
		}

		public bool isValid => unifiedAudioSource?.isValid == true;


		public readonly float songLength;
		public float songTime => unifiedAudioSource?.songTime ?? 0;
		public void Pause() => unifiedAudioSource?.Pause();
		public void Resume() => unifiedAudioSource?.Resume();
	}
}
