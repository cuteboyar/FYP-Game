/// <summary>
/// Will enable and disable objects as player goes in and out of range (distance)
/// </summary>

using System.Collections;
using System.Collections.Generic;
using UnityEngine;


namespace SunTemple {
	public class DistanceHide : MonoBehaviour {


		public int distance = 50;
		public bool visualizeDistance = true;
		public string playerTag = "Player";
		public GameObject[] objectsToDisable;
		[Tooltip("Disabled by default so courtyard gazebos, props, and Guild objects stay visible in Play Mode.")]
		public bool enableDistanceHiding = false;
		private GameObject Player;


		private bool scriptIsEnabled = true;
		private bool screenshotMode = false;	// setting this to true will effectively disable script. So that all objects are visible when taking screenshots in editor.




		void Start () {
			if (!enableDistanceHiding || screenshotMode) {
				if (objectsToDisable != null) {
					foreach (GameObject obj in objectsToDisable) {
						if (obj && !obj.activeSelf) {
							obj.SetActive(true);
						}
					}
				}
				scriptIsEnabled = false;
				return;
			}

			Player = FindActivePlayer();
			if (!Player) {
				Debug.LogWarning (this.GetType ().Name + ".cs on " + this.name + ", No object tagged with " + playerTag + " found in Scene", gameObject);
				scriptIsEnabled = false;
				return;
			}

			if (screenshotMode == false && scriptIsEnabled == true) {
				InvokeRepeating ("CheckForDistance", 0.2f, 0.4f);
			}
		}

		private GameObject FindActivePlayer() {
#if UNITY_2023_1_OR_NEWER
			var tpc = FindFirstObjectByType<StarterAssets.ThirdPersonController>();
#else
			var tpc = FindObjectOfType<StarterAssets.ThirdPersonController>();
#endif
			if (tpc != null && tpc.gameObject.activeInHierarchy)
				return tpc.gameObject;

			var armature = GameObject.Find("PlayerArmature");
			if (armature != null && armature.activeInHierarchy)
				return armature;

			var tagged = GameObject.FindGameObjectsWithTag(playerTag);
			GameObject fallback = null;
			for (int i = 0; i < tagged.Length; i++) {
				if (tagged[i] == null || !tagged[i].activeInHierarchy) continue;
				if (!tagged[i].name.Contains("FpsController"))
					return tagged[i];
				fallback = tagged[i];
			}
			return fallback;
		}	

	

		void CheckForDistance(){
			if (Mathf.Abs (Vector3.Distance (transform.position, Player.transform.position)) > distance) {
				foreach (GameObject obj in objectsToDisable) {
					if (obj && obj.transform) {
						obj.SetActive (false);
					}
				}
			} else {
				foreach (GameObject obj in objectsToDisable) {
					if (obj && obj.transform) {
						obj.SetActive (true);
					}
				}
			}

		}





		#if UNITY_EDITOR
		// Draw gizmos in editor for convenience
		void OnDrawGizmosSelected() {
			if (visualizeDistance) {
				Gizmos.color = Color.red;		
				Gizmos.DrawWireSphere (transform.position, distance);
			}

			if (objectsToDisable.Length > 0) {
				foreach(GameObject obj in objectsToDisable){
					if (obj != null) {
						if (obj.transform != null) {
							Gizmos.DrawLine (transform.position, obj.transform.position);
						}
					}
				}
			}
		}
		#endif




	}


}
