using System;
using System.Collections;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
public class TrackSelectorTemplate : Sfxable
{
	public GameObject trackImageTemplate;
	public MainMenuButton startButton;
	public RectTransform trackContent;
	public Scrollbar scrollx;
	public Scrollbar scrolly;
	public Transform tilesContainer;
	public Transform recordsContainer;
	
	public TextMeshProUGUI trackDescText;
	public Text trackAuthorText;
	public RadialOneVisible radial;
	public TextMeshProUGUI wayButtonText;
	public MainMenuButton sortButton;

	/// <summary>
	/// If true, populate menu only with valid tracks
	/// </summary>
	public bool checkForValid;
	protected Transform selectedTrack;
	protected enum SortingCond { Difficulty, Name };
	protected SortingCond curSortingCondition = SortingCond.Difficulty;
	protected bool loadCo;
	protected Coroutine containerCo;
	Coroutine loadRoutine;
	protected string persistentSelectedTrack;

	protected virtual void OnDisable()
	{
		if (loadRoutine != null) StopCoroutine(loadRoutine);
		loadRoutine = null; loadCo = false;
		F.I.move2Ref.action.performed -= CalculateTargetToSelect;
		persistentSelectedTrack = selectedTrack ? selectedTrack.name : persistentSelectedTrack;
	}
	protected virtual void OnEnable()
	{
		SwitchRoadType(true);

		// set sorting button text
		if(sortButton != null)
		{
			if (curSortingCondition == SortingCond.Name)
				sortButton.transform.GetChild(0).GetComponent<TextMeshProUGUI>().text = F.I.LocStr("Sorted by name");
			else
				sortButton.transform.GetChild(0).GetComponent<TextMeshProUGUI>().text = F.I.LocStr("Sorted by difficulty");
		}

		F.I.move2Ref.action.performed += CalculateTargetToSelect;
		if (loadRoutine != null) StopCoroutine(loadRoutine);
		loadRoutine = StartCoroutine(Load());
	}
	public void SortTrackList()
	{
		if (sortButton == null)
			return;
		curSortingCondition = (SortingCond)(((int)curSortingCondition + 1) % 2);
		if (curSortingCondition == SortingCond.Name)
			sortButton.transform.GetChild(0).GetComponent<TextMeshProUGUI>().text = F.I.LocStr("Sorted by name");
		else
			sortButton.transform.GetChild(0).GetComponent<TextMeshProUGUI>().text = F.I.LocStr("Sorted by difficulty");
		// reload 
		if (loadRoutine != null) StopCoroutine(loadRoutine);
		loadRoutine = StartCoroutine(Load(F.I.s_trackName, forceReload: true));
	}
	public virtual void SwitchRoadType(bool init = false)
	{
		int dir = 0;
		if (init)
		{
			if (F.I.randomPavement)
				F.I.s_roadType = PavementType.Random;
		}
		else
			dir = F.I.shiftInputRef.action.ReadValue<float>() > 0.5f ? -1 : 1;

		F.I.s_roadType = (PavementType)F.Wraparound((int)(F.I.s_roadType + dir), 0, F.I.pavementTypes + 1);
		F.I.randomPavement = F.I.s_roadType == PavementType.Random;
		wayButtonText.text = F.I.LocStr("Tex") + ": " + F.I.LocStr(F.I.s_roadType.ToString());
	}
	bool ValidCheck(bool trackValid)
	{
		if (checkForValid)
			return trackValid;
		return true;
	}
	bool TrackCheckDependingOnGameMode(string trackName)
	{
		if (F.I.tracks[trackName].isSkatePark && F.I.gameMode != GameMode.Skate && !(this is LoadSelector))
			return false;
		if (F.I.gameMode == GameMode.Arcade)
			return true;
		else if (F.I.gameMode == GameMode.Multiplayer && !ServerC.I.AmHost)
			return ValidCheck(F.I.tracks[trackName].valid); // show even not unlocked tracks for clients
		else if (F.I.gameMode == GameMode.Splitscreen)
			return F.I.tracks[trackName].unlocked && F.I.tracks[trackName].valid;
		else if (F.I.gameMode == GameMode.Skate)
			return F.I.tracks[trackName].isSkatePark;
		else
			return F.I.tracks[trackName].unlocked && ValidCheck(F.I.tracks[trackName].valid);
	}
	
	protected IEnumerator Load(string specificTrackName = null, bool forceReload = false)
	{
		loadCo = true;
		if (!trackContent || trackContent.childCount == 0 || !trackImageTemplate) { loadCo = false; yield break; }
		if (specificTrackName != null)
			F.I.s_trackName = specificTrackName;

		int visibleTracks = trackContent.GetChild(0).childCount + (trackContent.childCount > 1 ? trackContent.GetChild(1).childCount : 0);
		int validTracks = F.I.tracks.Count(t => TrackCheckDependingOnGameMode(t.Key));

		// A changed mode can replace the eligible tracks without changing their count.
		bool containsHiddenTrack = trackContent.Cast<Transform>()
			.SelectMany(group => group.Cast<Transform>())
			.Any(track => !F.I.tracks.ContainsKey(track.name) || !TrackCheckDependingOnGameMode(track.name));
		bool reloadContent = (visibleTracks != validTracks) || containsHiddenTrack || forceReload;

		bool[] existingTrackClasses;

		if (F.I.gameMode == GameMode.Arcade)
			existingTrackClasses = new[] { true };
		else
			existingTrackClasses = new bool[] { true, true };

		if (reloadContent)
		{
			for (int i = 0; i < trackContent.childCount; ++i)
			{  // remove tracks from previous entry
				Transform trackClass = trackContent.GetChild(i);
				for (int j = 0; j < trackClass.childCount; ++j)
				{
					//Debug.Log(trackClass.GetChild(j).name);
					Destroy(trackClass.GetChild(j).gameObject);
				}
			}

			string[] sortedTracks;
			// populate track grid	
			if (F.I.gameMode == GameMode.Arcade)
			{
				if (F.I.curArcadeNodeID == -1)
				{
					sortedTracks = new string[] { F.I.curVariant.nodes[F.I.targetArcadeNodeID].trackName };
				}
				else
				{
					sortedTracks = new string[F.I.curNode.connections.Length];
					for (int i = 0; i < sortedTracks.Length; ++i)
						sortedTracks[i] = F.I.curVariant.nodes[F.I.curNode.connections[i]].trackName;
				}
			}
			else
			{
				if (curSortingCondition == SortingCond.Name)
					sortedTracks = F.I.tracks.OrderBy(t => t.Key).Select(kv => kv.Key).ToArray();
				else //if(curSortingCondition == SortingCond.Difficulty)
					sortedTracks = F.I.tracks.OrderBy(t => t.Value.difficulty).Select(kv => kv.Key).ToArray();
			}

			foreach (var trackName in sortedTracks)
			{
				if (TrackCheckDependingOnGameMode(trackName))
				{
					int trackOrigin = 0;
					if (F.I.gameMode != GameMode.Arcade)
						trackOrigin = F.I.tracks[trackName].TrackOrigin;

					var newtrack = Instantiate(trackImageTemplate, trackContent.GetChild(trackOrigin));
					newtrack.name = trackName;
					newtrack.GetComponent<Image>().sprite = IMG2Sprite.LoadNewSprite(F.I.tracksPath + trackName + ".jpg");
					newtrack.SetActive(true);
					MobileTapTarget.Bind(newtrack, () =>
					{
						if (loadCo) return;
						selectedTrack = newtrack.transform;
						F.I.s_trackName = selectedTrack.name;
						SetTrackShaenigans();
					});
					existingTrackClasses[trackOrigin] = true;
					if (persistentSelectedTrack != null && persistentSelectedTrack == trackName)
					{
						selectedTrack = newtrack.transform;
					}
				}
			}
		}

		yield return null; // wait for one frame for active objects to refresh

		selectedTrack = null;

		for (int i = 0; i < existingTrackClasses.Length; ++i)
		{
			if (selectedTrack == null && existingTrackClasses[i])
			{
				if (trackContent.GetChild(i).childCount > 0)
				{
					Transform Trackclass = trackContent.GetChild(i);
					for (int j = 0; j < Trackclass.childCount; ++j)
					{
						if (Trackclass.GetChild(j).name == F.I.s_trackName)
						{
							selectedTrack = Trackclass.GetChild(j);
							break;
						}
					}
				}
			}
			// disable track classes without children (required for sliders to work)
			trackContent.GetChild(i).gameObject.SetActive(existingTrackClasses[i]);
		}

		if (selectedTrack == null)
		{
			//Debug.LogWarning("selectedTrack is null");
			for (int i = 0; i < trackContent.childCount && !selectedTrack; i++)
				if (trackContent.GetChild(i).childCount > 0) selectedTrack = trackContent.GetChild(i).GetChild(0);
		}
		if (!selectedTrack) { SetTrackShaenigans(); loadCo = false; yield break; }
		F.I.s_trackName = selectedTrack.name;

		radial?.gameObject.SetActive(selectedTrack);
		radial?.SetChildrenActive(trackContent);
		if (startButton) startButton.Select();
		SetTrackShaenigans();
		loadCo = false;
	}
	protected virtual void SetTrackShaenigans()
	{
		trackContent.GetChild(0).gameObject.SetActive(!F.I.randomTracks);
		if(trackContent.childCount > 1)
			trackContent.GetChild(1).gameObject.SetActive(!F.I.randomTracks);

		SetTiles();
		SetRecords();

		bool canSelectTrack = F.I.gameMode != GameMode.Multiplayer || (ServerC.I && ServerC.I.AmHost);
		if (scrollx) scrollx.gameObject.SetActive(!F.I.randomTracks && canSelectTrack);
		if (scrolly) scrolly.gameObject.SetActive(!F.I.randomTracks && canSelectTrack);

		radial?.gameObject.SetActive(!F.I.randomTracks);
		// set description
		if (selectedTrack == null)
		{
			FindSelectedTrackEqualToTrackname();
			if (selectedTrack == null)
			{
				Debug.LogError("selectedTrack is null");
				trackDescText.text = F.I.LocStr("Whoops.. No tracks available");
				trackAuthorText.text = "";
			}
		}
		else if (!F.I.randomTracks)
		{
			trackDescText.text = F.I.tracks[selectedTrack.name].LocalizedName + "\n\n" + F.I.tracks[selectedTrack.name].LocalizedDesc;

			if (F.I.tracks[selectedTrack.name].IsOriginal || F.I.tracks[selectedTrack.name].author == "")
				trackAuthorText.text = "";
			else
				trackAuthorText.text = F.I.tracks[selectedTrack.name].author;

			if (radial != null && radial.gameObject.activeSelf)
				radial.SetAnimTo(selectedTrack.parent.GetSiblingIndex());
		}

		// focus on track
		if (containerCo != null)
			StopCoroutine(containerCo);
		if (gameObject.activeInHierarchy && trackContent && scrollx && scrolly)
			containerCo = StartCoroutine(MoveToTrack());
	}
	protected void CalculateTargetToSelect(InputAction.CallbackContext ctx)
	{
		if (!selectedTrack || loadCo)
			return;
		Vector2 move2 = F.I.move2Ref.action.ReadValue<Vector2>();
		int mult = (F.I.shiftInputRef.action.ReadValue<float>() > 0) ? 5 : 1;
		int x = Mathf.RoundToInt(move2.x) * mult;
		int y = Mathf.RoundToInt(-move2.y) * mult;
		bool gotoHome = Input.GetKeyDown(KeyCode.Home);
		bool gotoEnd = Input.GetKeyDown(KeyCode.End);

		if (x != 0 || y != 0 || gotoHome || gotoEnd)
		{
			int posx = gotoHome ? 0 : gotoEnd ? selectedTrack.parent.childCount - 1 : x + selectedTrack.GetSiblingIndex();
			if (posx < 0)
				posx = 0;
			int posy = y + selectedTrack.parent.GetSiblingIndex();
			if (posy >= 0 && posy <= 3 && posx >= 0)
			{
				Transform tempSelectedTrack = null;
				for (int i = posy; i < trackContent.childCount && i >= 0;)
				{
					Transform selectedClass = trackContent.GetChild(i);
					if (selectedClass.childCount > 0)
					{
						if (posx >= selectedClass.childCount)
							posx = selectedClass.childCount - 1;
						tempSelectedTrack = selectedClass.GetChild(posx);
						//Debug.Log(tempSelectedTrack);
						break;
					}
					i = (y > 0) ? (i + 1) : (i - 1);
				}
				if (tempSelectedTrack != null && tempSelectedTrack != selectedTrack)
				{
					selectedTrack = tempSelectedTrack;
					F.I.s_trackName = selectedTrack.name;
					PlaySFX("fe-bitmapscroll");
				}

				// new track has been selected
				SetTrackShaenigans();
			}
		}
	}
	
	protected void SetRecords()
	{
		if (!recordsContainer) return;
		if (!F.I.randomTracks)
		{
			// Repair headers already loaded without records by earlier versions.
			if (selectedTrack) F.I.tracks[selectedTrack.name].records ??= new TrackRecords();
			for (int i = 0; i < recordsContainer.childCount; ++i)
			{
				Transform record = recordsContainer.GetChild(i);

				Record recordData = selectedTrack ? F.I.tracks[selectedTrack.name].records[i] : new Record(null, 0, 0);

				string valueStr = (recordData == null || recordData.playerName == null || recordData.secondsOrPts == 0
					|| (i <= 1 && recordData.secondsOrPts > 35000)) ? "" : recordData.playerName;

				record.GetChild(1).GetComponent<Text>().text = valueStr;

				if (recordData == null || recordData.secondsOrPts == 0 || recordData.secondsOrPts == 35999)
					valueStr = "";
				else
				{
					if (i <= 1) // lap, race, stunt, grip
						valueStr = TimeSpan.FromSeconds(recordData.secondsOrPts).ToLaptimeStr();
					else
						valueStr = Mathf.RoundToInt(recordData.secondsOrPts).ToString();
				}
				record.GetChild(2).GetComponent<Text>().text = valueStr;

				if (recordData != null && ((i > 0 && recordData.secondsOrPts > recordData.requiredSecondsOrPts)
					|| (i == 0 && recordData.secondsOrPts < recordData.requiredSecondsOrPts)))
					record.GetChild(2).GetComponent<Text>().color = Color.yellow;
				else
					record.GetChild(2).GetComponent<Text>().color = Color.white;
			}
		}
	}
	protected void SetTiles()
	{
		if (!tilesContainer || tilesContainer.childCount == 0) return;
		void AddTile(string spriteName)
		{
			var tile = Instantiate(tilesContainer.GetChild(0).gameObject, tilesContainer);
			tile.SetActive(true);
			tile.name = spriteName;
			try
			{
				tile.GetComponent<Image>().sprite = F.I.icons.First(i => i.name == spriteName);
			}
			catch
			{
				Debug.LogError(spriteName);
			}
		}

		for (int i = 1; i < tilesContainer.childCount; ++i)
			Destroy(tilesContainer.GetChild(i).gameObject);


		if (!F.I.randomTracks)
		{
			if (selectedTrack)
			{
				AddTile(Enum.GetName(typeof(CarGroup), F.I.tracks[selectedTrack.name].preferredCarClass));
				AddTile(Enum.GetName(typeof(Envir), F.I.tracks[selectedTrack.name].envir));
				AddTile((F.I.tracks[selectedTrack.name].difficulty).ToString());
				foreach (var flag in F.I.tracks[selectedTrack.name].icons)
					AddTile(F.I.IconNames[flag]);
			}
		}

		tilesContainer.gameObject.SetActive(!F.I.randomTracks);
	}
	protected bool FindSelectedTrackEqualToTrackname()
	{
		for (int i = 0; i < trackContent.childCount; ++i)
		{
			if (trackContent.GetChild(i).childCount > 0)
			{
				Transform Trackclass = trackContent.GetChild(i);
				for (int j = 0; j < Trackclass.childCount; ++j)
				{
					if (Trackclass.GetChild(j).name == F.I.s_trackName)
					{
						selectedTrack = Trackclass.GetChild(j);
						return true;
					}
				}
			}
		}
		Debug.LogError($"None of the tracks is {F.I.s_trackName}");
		return false;
	}

	protected IEnumerator MoveToTrack()
	{
		yield return null;
		if (!selectedTrack || F.I.randomTracks)
		{
			yield break;
		}
		float timer = 0;
		Vector2 initPos = trackContent.anchoredPosition;
		Vector2 targetPos = new Vector2(-((RectTransform)selectedTrack).anchoredPosition.x,
			-selectedTrack.parent.GetComponent<RectTransform>().anchoredPosition.y);
		Vector2 scrollInitPos = new Vector2(scrollx.value, scrolly.value);
		Vector2 scrollInitSize = new Vector2(scrollx.size, scrolly.size);
		float trackInGroupPos = F.I.InGroupPos(selectedTrack);
		float groupPos = trackContent.PosAmongstActive(selectedTrack.parent, false);
		Vector2 scrollTargetPos = new Vector2(trackInGroupPos, groupPos);
		Vector2 scrollTargetSize = new Vector2(1f / selectedTrack.parent.ActiveChildren(), 1f / trackContent.ActiveChildren());

		while (timer < 1)
		{
			float step = F.EasingOutQuint(timer);
			trackContent.anchoredPosition = Vector2.Lerp(initPos, targetPos, step);
			scrollx.value = Mathf.Lerp(scrollInitPos.x, scrollTargetPos.x, step);
			scrolly.value = Mathf.Lerp(scrollInitPos.y, scrollTargetPos.y, step);
			scrollx.size = Mathf.Lerp(scrollInitSize.x, scrollTargetSize.x, step);
			scrolly.size = Mathf.Lerp(scrollInitSize.y, scrollTargetSize.y, step);
			timer += Time.deltaTime;

			yield return null;
		}
	}
}
