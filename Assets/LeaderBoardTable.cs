using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
public class LeaderBoardTable : MonoBehaviour
{
	public GameObject LeaderboardRowPrefab;
	public Sprite knob;
	public Sprite crown;
	sealed class LocalRow
	{
		public Transform root;
		public TMP_Text driver, car, score;
		public int playerIndex;
	}
	readonly List<LocalRow> localRows = new();
	readonly Dictionary<string, Transform> multiplayerRows = new();
	GameObject localRowPrefab;
	static string CarLabel(string carName, string tuningClass)
	{
		if (F.I.randomCars) return F.I.LocStr("Random");
		string label = F.I.LocStr(carName);
		if (tuningClass?.Length == 1 && "SABCDEF".Contains(tuningClass))
			label += " (" + tuningClass + ")";
		return label;
	}

	public void RefreshSplitScreen(GameObject prefab, int activePlayer)
	{
		if (!prefab) return;
		if (localRowPrefab != prefab)
		{
			// Preserve the title row, matching the existing multiplayer table layout.
			for (int i = 1; i < transform.childCount; i++)
			{ transform.GetChild(i).gameObject.SetActive(false); Destroy(transform.GetChild(i).gameObject); }
			localRows.Clear(); localRowPrefab = prefab;
			multiplayerRows.Clear();
		}
		var players = F.I.splitScreenPlayers;
		bool championship = F.I.scoringType == ScoringType.Championship;
		var teamScores = F.I.teams ? players.Select(player => player.sponsor).Distinct()
			.ToDictionary(sponsor => sponsor, sponsor => SplitScreenSelector.I.TeamScore(sponsor)) : null;
		var order = Enumerable.Range(0, players.Count)
			.OrderByDescending(index => F.I.teams ? teamScores[players[index].sponsor] : championship ? players[index].Funds : players[index].score)
			.ThenBy(index => F.I.teams ? (int)players[index].sponsor : 0).ThenBy(index => index).ToArray();
		while (localRows.Count < players.Count)
		{
			var row = Instantiate(prefab, transform).transform;
			localRows.Add(new LocalRow { root = row, driver = row.GetChild(0).GetComponent<TMP_Text>(),
				car = row.GetChild(1).GetComponent<TMP_Text>(), score = row.GetChild(2).GetComponent<TMP_Text>() });
		}
		for (int i = 0; i < localRows.Count; i++)
		{
			var row = localRows[i]; row.root.gameObject.SetActive(i < players.Count);
			if (i >= players.Count) continue;
			int index = order[i]; var player = players[index]; row.playerIndex = index;
			row.root.name = player.name; row.root.SetSiblingIndex(i + 1);
			row.driver.text = (index + 1) + "P  " + player.name;
			row.car.text = player.car >= 0 && player.car < F.I.cars.Length
				? CarLabel(F.I.cars[player.car].name, F.I.GetTuningClass(player.car, player))
				: F.I.randomCars ? F.I.LocStr("Random") : "-";
			if (F.I.teams) row.car.text += " / " + F.I.LocStr(player.sponsor.ToString());
			float score = F.I.teams ? teamScores[player.sponsor] : championship ? player.Funds : player.score;
			row.score.text = (championship ? "$ " : "") + score.ToString("N0");
		}
		HighlightSplitScreenPlayer(activePlayer);
	}
	public void HighlightSplitScreenPlayer(int index)
	{
		foreach (var row in localRows)
		{
			Color color = row.playerIndex == index ? Color.white : new Color(.7f, .7f, .7f, 1);
			row.driver.color = row.car.color = row.score.color = color;
		}
	}
	
	private void OnEnable()
	{
		Refresh();
	}
	private void Start()
	{
		if (F.I.gameMode == GameMode.Splitscreen) return;
		ServerC.I.callbacks.PlayerJoined += Refresh;
		ServerC.I.callbacks.PlayerLeft += Refresh;

	}

	private void Refresh(List<int> list)
	{
		Refresh();
	}

	private void Refresh(List<LobbyPlayerJoined> list)
	{
		Refresh();
	}

	public void Refresh()
	{
		if (F.I.gameMode == GameMode.Splitscreen)
		{
			var selector = SplitScreenSelector.I;
			if (selector && selector.leaderboard == this) RefreshSplitScreen(selector.ShortLeaderboardRowPrefab, selector.ActiveMenuPlayerIndex);
			return;
		}
		if (localRowPrefab)
		{
			foreach (var row in localRows)
				if (row.root) { row.root.gameObject.SetActive(false); Destroy(row.root.gameObject); }
		}
		localRows.Clear(); localRowPrefab = null;
		var players = ServerC.I.ScoreSortedPlayers;
		var playerIds = new HashSet<string>(players.Select(player => player.Id));
		foreach (var id in multiplayerRows.Keys.Where(id => !playerIds.Contains(id)).ToArray())
		{
			var row = multiplayerRows[id];
			if (row) { row.gameObject.SetActive(false); Destroy(row.gameObject); }
			multiplayerRows.Remove(id);
		}
		// Update rows in place: READY/car/score changes must not destroy the
		// selected UI object or recreate pointer callbacks on every lobby event.
		int position = 1;
		foreach (var player in players)
		{
			multiplayerRows.TryGetValue(player.Id, out var row);
			row = Add(player, row);
			multiplayerRows[player.Id] = row;
			row.SetSiblingIndex(position++);
		}
	}
	Transform Add(Player player, Transform row)
	{
		bool created = !row;
		var newRow = row ? row : Instantiate(LeaderboardRowPrefab, transform).transform;
		newRow.name = player.NameGet();
		if (created && F.I.gameMode == GameMode.Multiplayer && MultiPlayerSelector.I && MultiPlayerSelector.I.leaderboard == this)
		{
			// Use the existing row as a click target, including the spaces between columns.
			var background = newRow.GetComponent<Graphic>();
			if (!background)
			{
				var image = newRow.gameObject.AddComponent<Image>();
				image.color = Color.clear;
				background = image;
			}
			background.raycastTarget = true;
			var clicks = newRow.GetComponent<EventTrigger>() ?? newRow.gameObject.AddComponent<EventTrigger>();
			var entry = new EventTrigger.Entry { eventID = EventTriggerType.PointerClick };
			string playerId = player.Id;
			entry.callback.AddListener(_ => MultiPlayerSelector.I.ShowPlayerActions(playerId));
			clicks.triggers.Add(entry);
		}

		newRow.GetChild(0).GetChild(0).GetComponent<Image>().sprite = (player.Id == ServerC.I.lobby.HostId) ? crown : knob;
		newRow.GetChild(0).GetChild(0).GetComponent<Image>().color = player.ReadyGet() ? Color.green : Color.yellow;
		newRow.GetChild(0).GetChild(1).GetComponent<TextMeshProUGUI>().text = player.NameGet();
		newRow.GetChild(0).GetChild(1).GetComponent<TextMeshProUGUI>().color = player.ReadColor();

		bool localPlayer = player.Id == ServerC.I.PlayerMe.Id;
		string carName = localPlayer ? F.I.cars[F.I.s_playerCarIdx].name : F.I.Car(player.carNameGet()).name;
		string tuningClass = localPlayer ? ServerC.I.LocalTuningClass :
			player.Data != null && player.Data.TryGetValue(ServerC.k_tuningClass, out var grade) ? grade.Value : string.Empty;
		newRow.GetChild(1).GetComponent<TextMeshProUGUI>().text = CarLabel(carName, tuningClass);

		newRow.GetChild(2).GetComponent<TextMeshProUGUI>().text = (F.I.scoringType == ScoringType.Championship ? "$ " : "") + player.ScoreGet().ToString();
		return newRow;
	}
	//void DefaultView()
	//{
	//	var newRow = Instantiate(LeaderboardRowPrefab, transform).transform;
	//	newRow.name = "Initializing";
	//	newRow.GetChild(0).GetChild(0).GetComponent<Image>().sprite = knob;
	//	newRow.GetChild(0).GetChild(0).GetComponent<Image>().color = Color.magenta;
	//	newRow.GetChild(0).GetChild(1).GetComponent<TextMeshProUGUI>().text = "";
	//	newRow.GetChild(0).GetChild(1).GetComponent<TextMeshProUGUI>().color = Color.magenta;
	//	newRow.GetChild(1).GetComponent<TextMeshProUGUI>().text = "STARTING";
	//	newRow.GetChild(2).GetComponent<TextMeshProUGUI>().text = "SERVER";
	//}
}

