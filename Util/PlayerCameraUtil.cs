using UnityEngine;

namespace ShredSaber.Util {
	/// <summary>
	/// Resolves the player's head camera transform during gameplay. Shared by the
	/// in-game floating screens (SongSplash, SessionInfoPanel) that place themselves
	/// relative to the player.
	/// </summary>
	static class PlayerCameraUtil {
		/// <summary>
		/// Finds the player's camera transform, preferring the game's own MainCamera
		/// component - the same transform every camera-following system in the game uses
		/// (SmoothCamera, SafeAreaRectChecker, MoveAndRotateWithMainCamera, ...). The
		/// Unity MainCamera tag alone can't be trusted: the gameplay camera object may
		/// not carry the tag, and the replay recorder re-tags its own camera at runtime.
		/// Falls back to Camera.main, an object named "Camera (eye)", then the first
		/// active camera. Returns null (and a null source) when nothing is found -
		/// callers keep retrying on a later tick.
		/// </summary>
		public static Transform FindHeadCamera(out string source) {
			var gameCamera = UnityEngine.Object.FindObjectOfType<MainCamera>();

			if(gameCamera != null) {
				source = "game MainCamera component";
				return gameCamera.transform;
			}

			var tagged = Camera.main;

			if(tagged != null) {
				source = "Camera.main";
				return tagged.transform;
			}

			// Fallbacks - the gameplay camera should be tagged MainCamera, but don't rely on it
			var eye = GameObject.Find("Camera (eye)");

			if(eye != null) {
				foreach(var c in eye.GetComponentsInChildren<Camera>(true)) {
					source = "'Camera (eye)'";
					return c.transform;
				}
			}

			foreach(var c in GameObject.FindObjectsOfType<Camera>())
				if(c.isActiveAndEnabled) {
					source = "first active camera";
					return c.transform;
				}

			source = null;
			return null;
		}
	}
}
