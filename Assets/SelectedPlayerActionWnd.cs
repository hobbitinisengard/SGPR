using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class SelectedPlayerActionWnd : MonoBehaviour
{
	public Text selectedPlayerName;
	public Button giveHostBtn;
	string selectedPlayerId;
	GameObject previousSelection;
	bool transferring;

	void Awake() => giveHostBtn.onClick.AddListener(GiveHost);

	public void Show(string playerId)
	{
		var player = ServerC.I.lobby?.Players.FirstOrDefault(p => p.Id == playerId);
		if (player == null) return;
		previousSelection = EventSystem.current ? EventSystem.current.currentSelectedGameObject : null;
		selectedPlayerId = playerId;
		selectedPlayerName.text = player.NameGet();
		gameObject.SetActive(true);
		transform.SetAsLastSibling();
		RefreshActions();
		if (giveHostBtn.interactable) giveHostBtn.Select();
		else if (EventSystem.current) EventSystem.current.SetSelectedGameObject(null);
	}

	void Update() => RefreshActions();
	void RefreshActions()
	{
		var server = ServerC.I;
		if (!server || server.lobby == null || !server.lobby.Players.Any(p => p.Id == selectedPlayerId))
		{
			Close();
			return;
		}
		giveHostBtn.interactable = !transferring && !server.HostMigrationInProgress && server.AmHost &&
			selectedPlayerId != server.lobby.HostId && server.ActionHappening == ActionHappening.InLobby &&
			!server.AnyClientsStillInRace;
	}

	async void GiveHost()
	{
		RefreshActions();
		if (!giveHostBtn.interactable) return;
		transferring = true;
		RefreshActions();
		try
		{
			if (await MultiPlayerSelector.I.GiveHostToPlayer(selectedPlayerId)) Close();
		}
		finally { transferring = false; }
	}

	public void Close()
	{
		if (!gameObject.activeSelf) return;
		gameObject.SetActive(false);
		if (!EventSystem.current || !MultiPlayerSelector.I || !MultiPlayerSelector.I.isActiveAndEnabled) return;
		if (previousSelection && previousSelection.activeInHierarchy)
			EventSystem.current.SetSelectedGameObject(previousSelection);
		else MultiPlayerSelector.I.startButton.Select();
	}
}
