using Newtonsoft.Json;
using PathCreation;
using RVP;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using SimpleFileBrowser;
using UnityEngine.Localization.Settings;

public class ReplayCam
{
	public int dist;
	public TrackCamera cam;
}

public partial class EditorPanel : MonoBehaviour
{
	const int connectorRadius = 5;
	/// <summary>
	/// Connector selector
	/// </summary>
	public class CSelector
	{
		Image infoImage;
		public Connector a, b;
		float distance = 0;
		public float Distance
		{
			get { return distance; }
			set
			{
				infoImage.color = Color.green;
				distance = value;
			}
		}
		public void Reset(bool resetDistance = false)
		{
			if (a != null)
				a.Hide();
			if (b != null)
				b.Hide();
			a = b = null;
			if (resetDistance)
			{
				distance = 0;
				infoImage.color = Color.white;
			}
		}
		public CSelector(Image infoImage)
		{
			this.infoImage = infoImage;
		}
	}
	public enum Mode
	{
		None, Terrain, Build, Connect, TestDriveArrow,
		SetCamera,
		Scalator,
		FillTool,
		StuntZonesTool,
		Cross,
		Spline
	}
	public GameObject bottomMenu;
	public Mode mode { get; private set; }
	[NonSerialized]
	public List<int> stuntpointsContainer = new List<int>();
	[NonSerialized]
	public List<int> waypointsContainer = new List<int>(32);
	public List<ReplayCam> replayCamsContainer = new List<ReplayCam>(32);
	public GameObject waypointTriggerPrefab;
	public GameObject pathFollower;
	public RenderTexture renderTexture;
	public YouSureDialog YouSurePanel;
	public Sprite elementSprite;
	public Sprite selectedElSprite;
	public GameObject TilesMain;
	public SC_TerrainEditor terrainEditor;
	public FlyCamera flyCamera;
	public RaceManager raceManager;
	public SavePanelWorks savePanel;
	public GameObject toolsPanel;
	public TMP_InputField trackNameInputField;
	public TMP_InputField trackDescInputField;
	public TMP_InputField trackAuthorInputField;
	public TMP_Dropdown trackDifficultyDropdown;
	CarGroup carGroup;
	public Transform invisibleLevel;
	public GameObject tileGroups;
	public GameObject arrowModel;
	GameObject arrow;
	/// <summary>
	/// Connector of a placed tile
	/// </summary>
	Connector placedConnector;
	/// <summary>
	/// Connector of the currentTile (not placed yet)
	/// </summary>
	Connector floatingConnector;
	public GameObject cameraMenu;
	public GameObject cameraPrefab;
	public GameObject infoText;
	public GameObject fillMenu;
	public GameObject replayCamerasContainer;
	public Transform mergedTrackCollidersContainer;
	public Image connectButtonImage;
	public Image snappingButtonImage;
	public Image scalatorButtonImage;
	public Slider WindExtX;
	public Slider WindExtZ;
	public Slider WindRanX;
	public Slider WindRanZ;
	public Slider initialRotationSlider;
	public Toggle isSkateParkToggle;
	LineRenderer ShowXAxisLineRenderer;
	public Button terrainBtn;
	Vector3? lastEditorCameraPosition;
	Quaternion lastEditorCameraRotation;
	Dictionary<string, GameObject> cachedTiles = new Dictionary<string, GameObject>();
	GameObject currentTileButton;
	Transform currentTilesPanel;
	UITest uiTest;
	AnimationCurve buttonAnimationCurve = new();
	Tile currentTile;
	Vector3? anchor;
	float yRot = 0;
	float xRot = 0;
	float zRot = 0;
	CSelector selector;
	bool curMirror;
	public bool overwriteTrackPicture = true;
	public GameObject placedTilesContainer { get; private set; }

	GameObject[] racingLineContainers;
	Vector4[] racingLine;

	public bool initialized { get; private set; }
	Vector3 curPosition;
	List<Connector> connectors = new();
	bool selectingOtherConnector;
	Coroutine closingPathCo;
	Coroutine DisplayCo;
	private Connector selectedConnector;
	private GameObject selectedCamera;
	private Transform selectedFlag;
	Vector3 windExternal, windRandom;
	const int maxWind = 300;
	GameObject skybox;
	GameObject envir;
	Terrain terrain;
	Predicate<Connector> isStuntZonePred = delegate (Connector c) { return c.isStuntZone; };
	Predicate<Connector> neverMark = delegate (Connector c) { return false; };
	private Vector3 intersectionSnapLocation = -Vector3.one;
	private bool isPathClosed;
	GameObject unityRoadMesh;

	bool _angleSnapping = true;
	float biggestPitPitDistance;
	float avgDistBetweenRamps;

	bool AngleSnapping
	{
		get { return _angleSnapping; }
		set
		{
			_angleSnapping = value;
			snappingButtonImage.color = _angleSnapping ? Color.green : Color.yellow;
		}
	}

	public bool loadingTrack { get; private set; }
	private void Awake()
	{
		ShowXAxisLineRenderer = GetComponent<LineRenderer>();
		F.I.stuntpointsContainer = stuntpointsContainer;
		F.I.replayCams = replayCamsContainer;
	}
	private void OnDisable()
	{
		tileGroups.SetActive(false);
		bottomMenu.SetActive(false);

		flyCamera.enabled = false;
		Cursor.visible = false;
	}
	private void Initialize()
	{
		tileGroups.SetActive(F.I.s_inEditor);
		bottomMenu.SetActive(F.I.s_inEditor);

		if (initialized)
			return;

		mode = Mode.Build;
		selector = new CSelector(scalatorButtonImage);
		uiTest = GetComponent<UITest>();
		currentTilesPanel = TilesMain.transform;
		if (F.I.s_inEditor)
		{
			flyCamera.enabled = true;
		}
		buttonAnimationCurve.AddKey(new Keyframe(0, 1));
		buttonAnimationCurve.AddKey(new Keyframe(.25f, .8f));
		buttonAnimationCurve.AddKey(new Keyframe(.5f, 1));
		placedTilesContainer = new GameObject("placedTilesContainer");

		racingLineContainers = new GameObject[raceManager.racingPaths.Length];
		for (int i = 0; i < raceManager.racingPaths.Length; ++i)
		{
			racingLineContainers[i] = new GameObject("racingLine" + i.ToString());
		}
		initialized = true;
	}

	public void SwitchAngleSnapping()
	{
		AngleSnapping = !AngleSnapping;
	}
	// public void SwitchXAxisRenderer(bool newState)
	// {
	// 	ShowXAxisLineRenderer.enabled = newState;
	// }
	public void SetPlacedAnchor(Connector c)
	{
		placedConnector = c;
	}
	public void SetFloatingConnector(Connector c)
	{
		floatingConnector = c;
	}
	void DeselectIconAndRemoveCurrentTile()
	{
		if (currentTile)
		{
			Destroy(currentTile.gameObject);
			if (currentTileButton != null)
				currentTileButton.GetComponent<Image>().sprite = elementSprite;
		}
	}
	public void SetWindExtX(float sliderVal)
	{
		windExternal.x = maxWind * sliderVal;
		ApplyWindToCloths();
	}
	public void SetWindExtZ(float sliderVal)
	{
		windExternal.z = maxWind * sliderVal;
		ApplyWindToCloths();
	}
	public void SetWindRanX(float sliderVal)
	{
		windRandom.x = maxWind * sliderVal;
		ApplyWindToCloths();
	}
	public void SetWindRanZ(float sliderVal)
	{
		windRandom.z = maxWind * sliderVal;
		ApplyWindToCloths();
	}
	public void SetInitialRotation()
	{
		placedTilesContainer.transform.rotation = Quaternion.Euler(0, initialRotationSlider.value, 0);
	}
	void ApplyWindToCloths()
	{
		for (int i = 0; i < placedTilesContainer.transform.childCount; ++i)
		{
			if (placedTilesContainer.transform.GetChild(i).name.Contains("flag"))
			{
				var cloth = placedTilesContainer.transform.GetChild(i).GetChild(0).GetChild(0).GetComponent<Cloth>();
				cloth.randomAcceleration = windRandom;
				cloth.externalAcceleration = windExternal;
			}
		}
	}
	void HideCurrentTile()
	{
		if (currentTile)
			currentTile.gameObject.SetActive(false);
		anchor = null;
		placedConnector = null;
		floatingConnector = null;
	}
	private void OnEnable()
	{
		if (F.I.s_inEditor)
			Initialize();
		ApplyEnvironmentLighting();
		Cursor.visible = true;
		ResetScale();
		YouSurePanel.gameObject.SetActive(false);
		flyCamera.enabled = true;
		if (lastEditorCameraPosition.HasValue)
		{ 
			flyCamera.transform.SetPositionAndRotation(lastEditorCameraPosition.Value, lastEditorCameraRotation);
		}
	}
	public void DisplayMessageFor(string str, float timer)
	{
		if (DisplayCo != null)
			StopCoroutine(DisplayCo);
		DisplayCo = StartCoroutine(DisplayMessage(str, timer));
	}
	IEnumerator DisplayMessage(string str, float timer)
	{
		infoText.GetComponent<TextMeshProUGUI>().text = str;
		yield return new WaitForSeconds(timer);
		infoText.GetComponent<TextMeshProUGUI>().text = "";
	}
	void RotateCurrentTileAround(in Vector3 axis, float angle)
	{
		currentTile.transform.RotateAround(currentTile.transform.localPosition, axis, angle);
	}
	public void SwitchDayNight(TimeOfDay timeOfDay)
	{
		F.I.s_timeOfDay = timeOfDay;

		ApplyEnvironmentLighting();
		skybox.GetComponent<SkyboxController>().SetNightTimeLights();
		SetEnvirLights();
		for (int i = 0; i < placedTilesContainer.transform.childCount; ++i)
		{
			placedTilesContainer.transform.GetChild(i).GetComponent<Tile>().UpdateLights();
		}
	}
	void ResetPath()
	{
		SetPathClosed(false);

		for (int i = 0; i< placedTilesContainer.transform.childCount; ++i)
		{
			Tile t = placedTilesContainer.transform.GetChild(i).GetComponent<Tile>();
			if(t.type == Tile.Type.Road)
			{
				for(int j=1; j< t.transform.childCount; ++j)
				{
					var c = t.transform.GetChild(j).GetComponent<Connector>();
					c.connection = null;
				}
			}
		}
		SwitchTo(Mode.Build);

		for (int i = 0; i < placedTilesContainer.transform.childCount; ++i)
		{
			Tile t = placedTilesContainer.transform.GetChild(i).GetComponent<Tile>();
			if (t.type == Tile.Type.Road)
			{
				for (int j = 1; j < t.transform.childCount; ++j)
				{
					var c = t.transform.GetChild(j).GetComponent<Connector>();
					c.GetComponent<Collider>().enabled = true;
				}
			}
		}
	}

	void Update()
	{
		if (!MobileControls.EditorDevicesConnected) return;
		if(!savePanel.gameObject.activeSelf)
		{
			if (Input.GetKeyDown(KeyCode.E))
			{
				SwitchAngleSnapping();
			}
			if (Input.GetKeyDown(KeyCode.R) && !Input.GetKey(KeyCode.LeftControl))
			{
				ResetPath();
			}
			if (Input.GetKey(KeyCode.LeftShift) && Input.GetKeyDown(KeyCode.N))
			{
				SwitchDayNight((TimeOfDay)F.Wraparound((int)F.I.s_timeOfDay + 1, 0, Info.TimeOfDays-1));
			}
		}
		
		if (Input.GetKeyDown(KeyCode.Escape) && mode != Mode.Spline)
		{
			SwitchTo(Mode.None);
		}
		switch (mode)
		{
			case Mode.TestDriveArrow:
				{
					Ray ray = Camera.main.ScreenPointToRay(Input.mousePosition);
					if (Physics.Raycast(ray, out RaycastHit hit, Mathf.Infinity,
							1 << F.I.roadLayer | 1 << F.I.terrainLayer))
					{
						arrow.transform.position = hit.point;
						if (Input.GetMouseButtonDown(1))
						{
							var euler = arrow.transform.eulerAngles;
							int dir = Input.GetKey(KeyCode.LeftShift) ? -1 : 1;
							yRot = (yRot + dir * 45) % 360;
							euler.y = yRot;
							arrow.transform.rotation = Quaternion.Euler(euler);
						}
						if (Input.GetMouseButtonDown(0))
						{ // GO TO DRIVE VIEW
							lastEditorCameraPosition = flyCamera.transform.position;
							lastEditorCameraRotation = flyCamera.transform.rotation;
							var arrow_pos = arrow.transform.position;
							var arrow_rot = arrow.transform.rotation;
							flyCamera.enabled = false;
							SwitchTo(Mode.None);
							raceManager.cam.isSkateCam = isSkateParkToggle.isOn;
							raceManager.StartFreeRoam(arrow_pos, arrow_rot);
							return;
						}
					}
				}
				break;
			case Mode.Build:
				{

					if (Input.GetKeyDown(KeyCode.Alpha1))
					{
						ResetScale();
					}
					float scroll = Input.mouseScrollDelta.y;




					if (uiTest.PointerOverUI())
					{
						HideCurrentTile();
						if (Input.GetMouseButtonDown(1))
							SwitchCurrentPanelTo(TilesMain);

						if (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1))
						{
							DeselectIconAndRemoveCurrentTile();
						}
					}
					else
					{ // MOUSE OVER THE EDITOR

						if (Input.GetKeyDown(KeyCode.LeftAlt))
						{ // pick tile
							HideCurrentTile();
							Ray ray = Camera.main.ScreenPointToRay(Input.mousePosition);
							if (Physics.Raycast(ray, out RaycastHit hit, Mathf.Infinity,
									 1 << F.I.roadLayer | 1 | 1 << F.I.pylonLayer))
							{
								var pickedTile = hit.transform.GetParentComponent<Tile>();
								if (pickedTile == null)
									return;
								curMirror = pickedTile.mirrored;
								if (pickedTile.transform.localScale.z != 1)
								{
									selector.Distance = pickedTile.Length();
									DisplayMessageFor(selector.Distance.ToString(), 3);
								}
								SetCurrentTileTo(GetButtonForTile(pickedTile.transform.name), pickedTile.Length(), pickedTile.transform.localRotation);
								invisibleLevel.position = new Vector3(0, pickedTile.transform.position.y, 0);
							}
						}
						if (Input.GetKey(KeyCode.X))
						{ // REMOVING 
							HideCurrentTile();
							Ray ray = Camera.main.ScreenPointToRay(Input.mousePosition);
							if (Physics.Raycast(ray, out RaycastHit hit, Mathf.Infinity, ~0 & ~(1 << F.I.invisibleLevelLayer)))
							{
								if (Input.GetMouseButtonDown(0))
								{
									SetPathClosed(false);
									Tile t = F.GetParentComponent<Tile>(hit.transform);
									if (t != null)
										Destroy(t.gameObject);
								}
							}
						}
						else if (currentTile)
						{// PLACING 

							if (Input.GetKey(KeyCode.Space))
							{
								HideCurrentTile();
							}
							else
							{
								currentTile.gameObject.SetActive(true);
							}

							if (Input.GetKeyDown(KeyCode.Q))
							{
								curMirror = currentTile.MirrorTile();
							}
							//debug_p = Camera.main.WorldToScreenPoint(currentTile.transform.position);
							if (Input.GetMouseButtonDown(0))
							{
								// PLACE TILE
								SetPathClosed(false);
								currentTile.SetPlaced();
								InstantiateNewTile(currentTileButton.name);
								StartCoroutine(ResetAnchors());

								return;
							}

							if (Input.GetKey(KeyCode.Z) && Input.GetKey(KeyCode.C))
							{ // normalize rotation
								if (currentTile)
								{
									xRot = 0;
									yRot = 0;
									zRot = 0;
									Destroy(currentTile.gameObject);
									InstantiateNewTile(currentTileButton.name);
								}
							}
							RaycastHit hit;
							if (Input.GetMouseButtonDown(1))
							{ // Y ROTATION
								int dir = Input.GetKey(KeyCode.LeftShift) ? -1 : 1;
								int amount = Input.GetKey(KeyCode.LeftControl) ? 10 : 45;
								if (Input.GetKey(KeyCode.Tab))
								{
									RotateCurrentTileAround(currentTile.transform.up, dir * amount);
								}
								else
								{
									RotateCurrentTileAround(Vector3.up, dir * amount);
									yRot = (yRot + dir * amount) % 360;
								}
							}
							if (scroll != 0)
							{
								float dir = (scroll > 0 ? -1 : 1);
								if (Input.GetKey(KeyCode.Tab))
								{ // SCALATOR
									float morePrecision = Input.GetKey(KeyCode.LeftShift) ? .25f : 1;
									selector.Distance = Mathf.Clamp(selector.Distance + dir * 2.5f * morePrecision, 10, 200);
									if (currentTile)
									{

										Destroy(currentTile.gameObject);
										InstantiateNewTile(currentTileButton.name);
									}
									DisplayMessageFor(selector.Distance.ToString("F1"), 1);
								}
								else if (Input.GetKey(KeyCode.Z))
								{// YAW ROTATION
									float morePrecision = Input.GetKey(KeyCode.LeftShift) ? .01f : 1;
									dir *= morePrecision;
									xRot = (xRot + dir) % 360;
									if (xRot % 90 == 0 && xRot != 0)
									{
										xRot = 0;
										var euler = currentTile.transform.eulerAngles;
										euler.x = ((currentTile.transform.GetComponent<MeshFilter>() == null) ? 0 : -90) + xRot;
										currentTile.transform.localRotation = Quaternion.Euler(euler);
									}
									else
									{
										RotateCurrentTileAround(currentTile.transform.right, dir);
									}
									DisplayMessageFor(xRot.ToString(), 1);
								}
								else if (Input.GetKey(KeyCode.C))
								{ // ROLL ROTATION
									zRot = (zRot + dir) % 360;
									if (zRot % 90 == 0 && zRot != 0)
									{
										zRot = 0;
										var euler = currentTile.transform.eulerAngles;
										euler.z = zRot;
										currentTile.transform.localRotation = Quaternion.Euler(euler);
									}
									else
									{
										RotateCurrentTileAround(currentTile.transform.forward, dir);
									}
									DisplayMessageFor(zRot.ToString(), 1);
								}
								else
								{
									var p = invisibleLevel.position;
									if (scroll > 0)
										p.y += Input.GetKey(KeyCode.LeftShift) ? 5 : 1;
									else
										p.y -= Input.GetKey(KeyCode.LeftShift) ? 5 : 1;
									invisibleLevel.position = p;
								}
							}
							Debug.DrawRay(currentTile.transform.position, 100 * currentTile.transform.right, Color.red);
							Ray ray = Camera.main.ScreenPointToRay(Input.mousePosition);

							if (Input.GetKey(KeyCode.LeftControl))
							{ // pick height
								if (Physics.Raycast(ray, out hit, Mathf.Infinity,
										1 << F.I.roadLayer | 1 << F.I.terrainLayer))
								{
									var p = invisibleLevel.position;
									p.y = hit.point.y;
									invisibleLevel.position = p;
								}
							}

							if (intersectionSnapLocation != -Vector3.one)
							{
								curPosition = intersectionSnapLocation;
								currentTile.transform.position = curPosition;
							}
							else if (Physics.Raycast(ray, out hit, Mathf.Infinity,
									1 << F.I.invisibleLevelLayer | 1 << F.I.roadLayer | 1 << F.I.terrainLayer))
							{ // tile preview location
								curPosition = hit.point;
								if (anchor == null && placedConnector != null && floatingConnector != null)
								{
									if (AngleSnapping)
									{
										bool reverse = Vector3.Dot(placedConnector.transform.up, floatingConnector.transform.up) < 0;

										Vector3 target = placedConnector.transform.up;

										if (reverse)
											target = -target;

										Vector3 rotAxis = Vector3.Cross(floatingConnector.transform.up, target);
										float angle = Vector3.Angle(floatingConnector.transform.up, target);
										RotateCurrentTileAround(rotAxis, angle);

										target = placedConnector.transform.forward;
										rotAxis = Vector3.Cross(floatingConnector.transform.forward, target);
										angle = Vector3.Angle(floatingConnector.transform.forward, target);
										RotateCurrentTileAround(rotAxis, angle);
									}

									currentTile.transform.position += placedConnector.transform.position - floatingConnector.transform.position;
									//Debug.DrawRay(currentTile.transform.position, placedConnector.Value - floatingConnector.Value, Color.red, 1);
									//Debug.Break();
									anchor = currentTile.transform.position;
								}
								else
								{
									if (anchor.HasValue)
									{
										if ((placedConnector == null && floatingConnector == null)
										|| (anchor.HasValue && Vector3.Distance(hit.point, anchor.Value) > 4 * connectorRadius))
										{
											anchor = null;
											currentTile.transform.position = hit.point;
										}
									}
									else
										currentTile.transform.position = hit.point;
								}
							}
						}
					}
				}
				break;
			case Mode.Connect:
				{
					if (selectingOtherConnector)
					{
						flyCamera.transform.GetComponent<Camera>().cullingMask |= 1 << F.I.connectorLayer;

						if (Input.GetMouseButtonDown(0))
						{
							Ray ray = Camera.main.ScreenPointToRay(Input.mousePosition);
							if (Physics.Raycast(ray, out RaycastHit hit, Mathf.Infinity, 1 << F.I.connectorLayer))
							{
								var c = hit.transform.GetComponent<Connector>();
								if (!c.marked)
								{
									selectedConnector = c;
									flyCamera.transform.GetComponent<Camera>().cullingMask &= ~(1 << F.I.connectorLayer);
								}
							}
						}
					}
				}
				break;
			case Mode.Cross:
				{
					if (selector.a == null || selector.b == null) // searching to add connectors
					{
						if (Input.GetMouseButtonDown(0))
						{
							Ray ray = Camera.main.ScreenPointToRay(Input.mousePosition);

							if (Physics.Raycast(ray, out RaycastHit hit, Mathf.Infinity, 1 << F.I.connectorLayer))
							{
								var c = hit.transform.GetComponent<Connector>();
								if (!c.marked)
								{
									c.Colorize(Connector.red);

									if (selector.a == null)
									{
										selector.a = c;
									}
									else
									{
										selector.b = c;

										Vector3 centerA = selector.a.transform.parent.position;
										Vector3 centerB = selector.b.transform.parent.position;
										Vector3 VecA = (selector.a.transform.position - centerA).normalized;
										Vector3 VecB = (selector.b.transform.position - centerB).normalized;

										if (LineLineIntersection(out Vector3 intersection, centerA, VecA * 1000, centerB, VecB * 1000))
										{
											intersectionSnapLocation = intersection;
											SwitchTo(Mode.Build);
										}
									}
								}
							}
						}
					}
				}
				break;
			case Mode.SetCamera:
				{
					if (Input.GetMouseButtonDown(0))
					{
						Ray ray = Camera.main.ScreenPointToRay(Input.mousePosition);
						if (Physics.Raycast(ray, out RaycastHit hit, Mathf.Infinity, 1 << F.I.cameraLayer | 1 << F.I.connectorLayer))
						{
							if (hit.transform.gameObject.layer == F.I.cameraLayer)
							{
								if (Input.GetKey(KeyCode.X))
									Destroy(hit.transform.gameObject);
								else
								{
									selectedCamera = hit.transform.gameObject;
									flyCamera.transform.GetComponent<Camera>().cullingMask |= 1 << F.I.connectorLayer;
									DisplayMessageFor("Selected", 1);
								}
							}
							else if (selectedCamera)
							{
								hit.transform.gameObject.GetComponent<Connector>().SetCamera(
										selectedCamera.GetComponent<TrackCamera>());
								flyCamera.transform.GetComponent<Camera>().cullingMask &= ~(1 << F.I.connectorLayer);
							}
						}
					}
				}
				break;
			case Mode.Spline:
				UpdateSplineMode();
				break;
			case Mode.Scalator:
				{
					if (selector.Distance == 0) // searching to add connectors
					{
						Ray ray = Camera.main.ScreenPointToRay(Input.mousePosition);
						if (Physics.Raycast(ray, out _, Mathf.Infinity, 1 << F.I.roadLayer | 1 << F.I.connectorLayer))
						{
							flyCamera.transform.GetComponent<Camera>().cullingMask |= 1 << F.I.connectorLayer;
							if (Input.GetMouseButtonDown(0))
							{
								if (Physics.Raycast(ray, out RaycastHit hit2, Mathf.Infinity, 1 << F.I.connectorLayer))
								{
									var c = hit2.transform.GetComponent<Connector>();
									if (!c.marked)
									{
										c.Colorize(Connector.red);

										if (selector.a == null)
										{
											selector.a = c;
										}
										else
										{
											selector.b = c;
											selector.Distance = Vector3.Distance(selector.a.transform.position, selector.b.transform.position);
											SwitchTo(Mode.Build);
										}
									}
								}
							}
						}
						else
						{
							flyCamera.transform.GetComponent<Camera>().cullingMask &= ~(1 << F.I.connectorLayer);
						}
					}
					else
					{
						selector.Reset(true);
					}
				}
				break;
			case Mode.FillTool:
				if (Input.GetMouseButtonDown(0))
				{
					Ray r = Camera.main.ScreenPointToRay(Input.mousePosition);
					if (Physics.Raycast(r, out RaycastHit hit, Mathf.Infinity, 1 << F.I.flagLayer))
					{
						selectedFlag = hit.transform;
						fillMenu.SetActive(true);
					}
				}
				break;
			case Mode.StuntZonesTool:
				{
					if (Input.GetMouseButtonDown(0))
					{
						Ray ray = Camera.main.ScreenPointToRay(Input.mousePosition);
						var hits = Physics.RaycastAll(ray, Mathf.Infinity, 1 << F.I.connectorLayer);
						foreach (var h in hits)
						{
							var c = h.transform.GetComponent<Connector>();
							c.isStuntZone = !c.isStuntZone;
							c.Colorize(c.isStuntZone ? Connector.red : Connector.blue);
						}
					}
				}
				break;
			default:
				break;
		}
	}

	private void ResetScale()
	{
		selector.Reset(true);
		scalatorButtonImage.color = Color.white;
		if (currentTile)
		{
			Destroy(currentTile.gameObject);
			InstantiateNewTile(currentTileButton.name);
		}
	}

	IEnumerator ResetAnchors()
	{
		yield return null;
		placedConnector = null;
		floatingConnector = null;
		anchor = null;
		intersectionSnapLocation = -Vector3.one;
	}

	/// <summary>
	/// Returns center of connector's tile surface
	/// </summary>
	//Vector3 GetCenter(Connector c)
	//{
	//	Vector3 center = Vector3.zero;
	//	GameObject tileMain = c.transform.parent.GetChild(0).gameObject;
	//	tileMain.layer = F.I.selectionLayer;
	//	Vector3 rayPoint = tileMain.transform.position;
	//	rayPoint.y += 100;
	//	if (Physics.Raycast(rayPoint, Vector3.down, out RaycastHit hit, Mathf.Infinity, 1 << F.I.selectionLayer))
	//	{
	//		center = rayPoint;
	//		center.y = hit.point.y;
	//	}
	//	else
	//	{
	//		Debug.LogError("GetCenter failed");
	//	}
	//	tileMain.layer = F.I.roadLayer;
	//	return center;
	//}
	/// <param name="intersection">returned intersection</param>
	/// <param name="linePoint1">start location of the line 1</param>
	/// <param name="lineDirection1">direction of line 1</param>
	/// <param name="linePoint2">start location of the line 2</param>
	/// <param name="lineDirection2">direction of line2</param>
	public static bool LineLineIntersection(out Vector3 intersection,
			 Vector3 linePoint1, Vector3 lineDirection1,
			 Vector3 linePoint2, Vector3 lineDirection2)
	{

		Vector3 lineVec3 = linePoint2 - linePoint1;
		Vector3 crossVec1and2 = Vector3.Cross(lineDirection1, lineDirection2);
		Vector3 crossVec3and2 = Vector3.Cross(lineVec3, lineDirection2);
		float planarFactor = 0;// Vector3.Dot(lineVec3, crossVec1and2);

		//is coplanar, and not parallel
		if (Mathf.Abs(planarFactor) < 0.0001f
							&& crossVec1and2.sqrMagnitude > 0.0001f)
		{
			float s = Vector3.Dot(crossVec3and2, crossVec1and2) / crossVec1and2.sqrMagnitude;
			intersection = linePoint1 + (lineDirection1 * s);
			return true;
		}
		else
		{
			intersection = Vector3.zero;
			return false;
		}
	}
	async Task SetFlagsTexture(string texturePath)
	{
		if (texturePath.Length > 0)
		{
			var mr = selectedFlag.GetComponent<Renderer>();
			mr.material = new Material(mr.material);
			selectedFlag.name = texturePath;
			mr.material.mainTexture = await F.GetRemoteTexture(texturePath);
			selectedFlag.GetParentComponent<Tile>().url = texturePath;
		}
	}
	public async void SetFillFromURL(string path)
	{
		await SetFlagsTexture(path);
	}

	public void AddTrackCamera()
	{
		AddTrackCamera(flyCamera.transform.position);
	}
	public void AddTrackCamera(Vector3 position)
	{
		selectedCamera = Instantiate(cameraPrefab, replayCamerasContainer.transform);
		selectedCamera.transform.position = position;
	}
	class LoopReplacement
	{
		public int offset;
		public Vector3[] points;
	}
	Transform FindTileByName(string name)
	{
		for (int i = 0; i < placedTilesContainer.transform.childCount; ++i)
		{
			if (placedTilesContainer.transform.GetChild(i).name.Contains(name))
			{
				return placedTilesContainer.transform.GetChild(i);
			}
		}
		return null;
	}
	IEnumerator CreateRacingPath()
	{
		// A failed or cancelled rebuild must not retain a previously valid line.
		SetPathClosed(false);
		connectors.Clear();
		if (isSkateParkToggle.isOn || F.I.gameMode == GameMode.Skate)
		{
			CreateSkateRacingPath();
			loadingTrack = false;
			yield break;
		}

		List<Vector3> Lpath = new List<Vector3>(100);
		List<Vector3> Rpath = new List<Vector3>(100);
		List<LoopReplacement> replacements = new();
		List<Connector> pathEntries = new();
		bool hasAlternativePaths = false;

		Transform startline = FindTileByName("startline");
		if (startline == null)
		{
			Debug.Log("No startline");
			loadingTrack = false;
			yield break;
		}

		// get connector-B of startline
		Connector begin = startline.GetChild(2).GetComponent<Connector>();
		Connector cur = begin;
		{
			int i = 0;
			while (cur != null && i < 10000)
			{
				if (cur.connection == null)
				{
					if (selectedConnector)
					{
						cur.Colorize(Connector.green);
						cur.connection = selectedConnector;
						selectedConnector = null;
						selectingOtherConnector = false;
					}
					else
					{
						if (!cur.marked)
						{
							cur.Colorize(Connector.red);
							connectors.Add(cur);
						}
						//Debug.DrawRay(cur.transform.position, Vector3.up * 100, Color.red);
						selectingOtherConnector = true;
						yield return null;
					}
				}
				if (cur.connection)
				{
					if (!cur.marked)
					{
						connectors.Add(cur);
						cur.Colorize(Connector.green);
					}
					cur = cur.connection; // now on the other tile

					if (cur.transform.parent.name.Contains("loop"))
					{
						replacements.Add(new LoopReplacement
						{
							offset = Lpath.Count,
							points = cur.PathsExtra()
						});
					}

					pathEntries.Add(cur);
					hasAlternativePaths |= cur.HasAlternativePath;
					cur.Paths(out var lpath, out var rpath);
					Lpath.AddRange(lpath);
					Rpath.AddRange(rpath);
					
					cur.Colorize(Connector.green);
					connectors.Add(cur);
					cur = cur.Opposite(); // now on the opposite side of the tile
					if (cur == begin)
					{
						break;
					}
					i++;
				}
			}

			if (i >= 10000 || i < 2)
			{
				DisplayMessageFor(F.I.LocStr("Bad racingpath. Press R to reset it"),5);
				loadingTrack = false;
				yield break;
			}
		}

		bool trackPathDuplicates = false;
		for (int i = 1; i < Rpath.Count; ++i)
		{
			if (Rpath[i] == Rpath[i - 1])
			{
				Debug.DrawLine(Rpath[i], Rpath[i] + Vector3.up * 100, Color.red, 10);
				trackPathDuplicates = true;
			}
			if (Lpath[i] == Lpath[i - 1])
			{
				Debug.DrawLine(Lpath[i], Lpath[i] + Vector3.up * 100, Color.red, 10);
				trackPathDuplicates = true;
			}
		}
		if (trackPathDuplicates)
		{
			DisplayMessageFor("Rpath duplicate found", 2);
			loadingTrack = false;
			yield break;
		}

		//var middles = new GameObject().transform;
		List<Vector3> middlesOfRoad = new(Lpath.Count);
		for (int i = 0; i < Lpath.Count; ++i)
		{
			middlesOfRoad.Add((Lpath[i] + Rpath[i]) / 2f);
			//var go = GameObject.CreatePrimitive(PrimitiveType.Sphere).transform;
			//go.parent = middles;
			//go.position = middlesOfRoad[^1];
		}

		//var Ls = new GameObject().transform;
		//foreach(var l in Lpath)
		//{
		//          var go = GameObject.CreatePrimitive(PrimitiveType.Sphere).transform;
		//          go.parent = Ls;
		//          go.position = l;
		//      }

		//      var Rs = new GameObject().transform;
		//      foreach (var l in Rpath)
		//      {
		//          var go = GameObject.CreatePrimitive(PrimitiveType.Sphere).transform;
		//          go.parent = Rs;
		//          go.position = l;
		//      }


		for (int i = 0; i < raceManager.racingPaths.Length; ++i)
		{
			raceManager.racingPaths[i].gameObject.layer = F.I.racingLineLayers[i];

			var pathLeft = Lpath;
			var pathRight = Rpath;
			var pathMiddle = middlesOfRoad;
			var pathReplacements = replacements;
			// Keep both routes available. FollowAI already randomly chooses one
			// of these lines per car/lap. The shared progress/camera lines (0/1)
			// stay on the primary route, consistently on every network client.
			bool alternate = i >= (raceManager.racingPaths.Length + 1) / 2;
			if (hasAlternativePaths && alternate)
			{
				pathLeft = new List<Vector3>(Lpath.Count);
				pathRight = new List<Vector3>(Rpath.Count);
				pathReplacements = new List<LoopReplacement>();
				foreach (var entry in pathEntries)
				{
					if (entry.transform.parent.name.Contains("loop"))
						pathReplacements.Add(new LoopReplacement { offset = pathLeft.Count, points = entry.PathsExtra() });
					entry.Paths(out var left, out var right, alternative: true);
					pathLeft.AddRange(left);
					pathRight.AddRange(right);
				}
				pathMiddle = new List<Vector3>(pathLeft.Count);
				for (int j = 0; j < pathLeft.Count; j++)
					pathMiddle.Add((pathLeft[j] + pathRight[j]) * .5f);
			}
			List<Vector3> leftPathReference, rightPathReference;
			K1999 k1999;
			if (i == 0)
			{// path is universalPath
				k1999 = new K1999(0);
				leftPathReference = pathLeft;
				rightPathReference = pathRight;
			}
			else
			{
				k1999 = new();
				if (i == 1)
				{
					leftPathReference = pathLeft;
					rightPathReference = pathMiddle;
				}
				else if (i == 2)
				{
					leftPathReference = pathMiddle;
					rightPathReference = pathRight;
				}
				else
				{
					leftPathReference = pathLeft;
					rightPathReference = pathRight;
				}
			}

			k1999.LoadData(leftPathReference, rightPathReference);
			k1999.CalcRaceLine();
			racingLine = k1999.GetRacingLine(leftPathReference, rightPathReference);

			if (pathReplacements != null)
			{
				foreach (var r in pathReplacements)
				{
					for (int j = 0; j < r.points.Length; ++j)
					{
						racingLine[r.offset + j].x = r.points[j].x;
						racingLine[r.offset + j].y = r.points[j].y;
						racingLine[r.offset + j].z = r.points[j].z;
						racingLine[r.offset + j].w = 0; // as if no turns -> makes car go fast
					}
				}
			}

			raceManager.racingPaths[i].bezierPath = new BezierPath(racingLine.ToArray(), true, PathSpace.xyz);

			SetPathClosed(true);
			connectButtonImage.color = Color.green;
			pathFollower.SetActive(true);

			// destroy old castable points
			for (int j = 0; j < racingLineContainers[i].transform.childCount; ++j)
			{
				Destroy(racingLineContainers[i].transform.GetChild(j).gameObject);
			}
			// Create castable points
			float progress = 0;
			if (raceManager.racingPaths[i].path.length > 10000)
			{
				Debug.LogError("Path > 10000");
				loadingTrack = false;
				yield break;
			}
			else
			{
				for (int j = 0; j < 10000 && progress < raceManager.racingPaths[i].path.length; ++j)
				{
					GameObject castable = GameObject.CreatePrimitive(PrimitiveType.Sphere);
					Destroy(castable.GetComponent<MeshRenderer>());
					castable.transform.position = raceManager.racingPaths[i].path.GetPointAtDistance(progress);
					castable.transform.parent = racingLineContainers[i].transform;
					var col = castable.GetComponent<SphereCollider>();
					col.radius = 1;
					col.isTrigger = true;
					castable.layer = F.I.racingLineLayers[i];
					castable.name = progress.ToString(CultureInfo.InvariantCulture);
					progress += F.I.racingPathResolution;
				}
			}
		}

		// generate stuntpoints and replayCams for cars
		stuntpointsContainer.Clear();
		replayCamsContainer.Clear();
		foreach (var c in connectors)
		{
			if (c.isStuntZone || c.trackCamera != null)
			{
				Collider[] hits = Physics.OverlapSphere(c.transform.position + Vector3.up, 30, 1 << F.I.racingLineLayers[0]);
				float min = 999;
				int closestIdx = 0;
				for (int j = 0; j < hits.Length; ++j)
				{
					float distance = Vector3.Distance(hits[j].transform.position, c.transform.position);
					if (distance < min)
					{
						min = distance;
						closestIdx = j;
					}
				}
				if (c.isStuntZone)
					stuntpointsContainer.Add(int.Parse(hits[closestIdx].name));
				if (c.trackCamera != null)
				{
					replayCamsContainer.Add(new ReplayCam { cam = c.trackCamera, dist = int.Parse(hits[closestIdx].name) });
				}
			}
		}
		replayCamsContainer.Sort((ReplayCam a, ReplayCam b) => { return a.dist.CompareTo(b.dist); });

		//Debug.Log("racingpath length:" + F.I.universalPath.path.length);
		loadingTrack = false;
	}
	void CreateSkateRacingPath()
	{
		Transform startTile = FindTileByName("startGround") ?? FindTileByName("startline");
		List<Vector4> points = new();
		if (startTile)
		{
			// The tile stores the two edges of its path under its first connector.
			foreach (var connector in startTile.GetComponentsInChildren<Connector>())
			{
				if (connector.transform.childCount < 2) continue;
				connector.Paths(out var left, out var right);
				for (int i = 0; i < Mathf.Min(left.Length, right.Length); ++i)
				{
					Vector3 point = (left[i] + right[i]) * 0.5f;
					if (points.Count == 0 || Vector3.Distance((Vector3)points[^1], point) > 0.001f)
						points.Add(new Vector4(point.x, point.y, point.z, 0));
				}
				break;
			}
		}
		if (points.Count < 3)
		{
			SetPathClosed(false);
			DisplayMessageFor("Skate: startGround/startline needs at least three path points", 5);
			return;
		}
		racingLine = points.ToArray();
		for (int i = 0; i < raceManager.racingPaths.Length; ++i)
		{
			raceManager.racingPaths[i].bezierPath = new BezierPath(racingLine, false, PathSpace.xyz);
			raceManager.racingPaths[i].gameObject.layer = F.I.racingLineLayers[i];
			for (int j = racingLineContainers[i].transform.childCount - 1; j >= 0; --j)
				Destroy(racingLineContainers[i].transform.GetChild(j).gameObject);
		}
		stuntpointsContainer.Clear();
		replayCamsContainer.Clear();
		// This flag marks a usable editor path; Skate deliberately uses an open path.
		SetPathClosed(true);
	}
	void SetPathClosed(bool val)
	{
		isPathClosed = val;
		connectButtonImage.color = val ? Color.green : Color.yellow;
		pathFollower.SetActive(val);
		if (!val)
			racingLine = null;
	}
	void ClearConnectors()
	{
		selectedConnector = null;
		selectingOtherConnector = false;
		if (closingPathCo != null)
			StopCoroutine(closingPathCo);
		foreach (var c in connectors)
		{
			if (c.marked)
				c.Hide();
		}

		connectors.Clear();
	}
	GameObject GetButtonForTile(in string tileName)
	{

		for (int j = 0; j < tileGroups.transform.childCount; ++j)
		{
			var group = tileGroups.transform.GetChild(j);
			for (int i = 0; i < group.childCount; ++i)
			{
				if (group.GetChild(i).name == tileName)
					return group.GetChild(i).gameObject;
			}
		}
		Debug.LogError("No tile named:" + tileName);
		return null;
	}
	public void SetCurrentTileTo(GameObject button)
	{
		SetCurrentTileTo(button, null, null);
	}
	public void SetCurrentTileTo(GameObject button, float? Length = null, Quaternion? localRotation = null)
	{
		// play GUI animation
		DeselectIconAndRemoveCurrentTile();
		if (currentTileButton)
			currentTileButton.transform.parent.gameObject.SetActive(false);
		currentTileButton = button;
		currentTileButton.GetComponent<Image>().sprite = selectedElSprite;
		SwitchCurrentPanelTo(currentTileButton.transform.parent.gameObject);
		StartCoroutine(AnimateButton(button.transform.GetChild(0)));

		//PlaySFX("click");
		InstantiateNewTile(button.name, Length, localRotation);
		if (mode == Mode.Spline) FitSplinePreview();
	}
	void InstantiateNewTile(string name, float? distance = null, Quaternion? localRotation = null, Vector3? position = null,
			bool? mirror = null, string url = null)
	{
		GameObject original;
		if (cachedTiles.ContainsKey(name))
		{
			original = cachedTiles[name];
		}
		else
		{
			original = Resources.Load<GameObject>(F.I.editorTilesPath + name);
			cachedTiles.Add(name, original);
		}
		currentTile = Instantiate(original, placedTilesContainer.transform)
				.transform.GetComponent<Tile>();


		currentTile.transform.position = position == null ? curPosition : position.Value;

		localRotation ??= Quaternion.Euler(new Vector3(
				((currentTile.transform.GetComponent<MeshFilter>() != null) ? -90 : 0) + xRot, yRot, zRot));

		currentTile.transform.localRotation = localRotation.Value;
		currentTile.GetComponent<Tile>().panel = this;

		mirror ??= curMirror;

		if (mirror.Value)
			currentTile.MirrorTile();

		distance ??= selector.Distance;

		currentTile.AdjustScale(distance.Value);
		currentTile.name = name;

		if (url != null && url.Length > 0)
		{
			try
			{
				var main = currentTile.transform.GetChild(0);
				for (int i = 0; i < main.childCount; ++i)
				{
					if (main.GetChild(i).gameObject.layer == F.I.flagLayer)
					{
						selectedFlag = main.GetChild(i);
						SetFillFromURL(url);
						currentTile.url = url;

						break;
					}
				}
			}
			catch
			{

			}

		}
	}
	public void SwitchToStuntzones()
	{
		SwitchTo(Mode.StuntZonesTool);
	}
	public void SwitchToFill()
	{
		SwitchTo(Mode.FillTool);
	}
	public void SwitchToCross()
	{
		SwitchTo(Mode.Cross);
	}
	public void SwitchTo(Mode mode)
	{
		if (this.mode == mode && this.mode != Mode.None && this.mode != Mode.Connect)
		{
			SwitchTo(Mode.None);
		}
		else
		{
			switch (this.mode)
			{ // close current mode
				case Mode.None:
					break;
				case Mode.Terrain:
					terrainEditor.enabled = false;
					invisibleLevel.gameObject.SetActive(true);
					break;
				case Mode.Build:
					anchor = null;
					floatingConnector = null;
					placedConnector = null;
					intersectionSnapLocation = -Vector3.one;
					currentTilesPanel.gameObject.SetActive(false);
					break;
				case Mode.Connect:
					pathFollower.SetActive(false);
					ClearConnectors();
					flyCamera.transform.GetComponent<Camera>().cullingMask &= ~(1 << F.I.connectorLayer);
					break;
				case Mode.TestDriveArrow:
					if (arrow)
						Destroy(arrow);
					break;
				case Mode.SetCamera:
					selectedCamera = null;
					cameraMenu.gameObject.SetActive(false);
					UnmarkAllAndDisableCollidersOfConnectedConnectors();
					flyCamera.transform.GetComponent<Camera>().cullingMask &= ~(1 << F.I.connectorLayer | 1 << F.I.cameraLayer);
					break;
				case Mode.Spline:
					CloseSplineMode();
					break;
				case Mode.Scalator:
					flyCamera.transform.GetComponent<Camera>().cullingMask &= ~(1 << F.I.connectorLayer);
					selector.Reset();
					break;
				case Mode.FillTool:
					fillMenu.SetActive(false);
					break;
				case Mode.StuntZonesTool:

					flyCamera.transform.GetComponent<Camera>().cullingMask &= ~(1 << F.I.connectorLayer);

					UnmarkAllAndDisableCollidersOfConnectedConnectors();

					break;
				case Mode.Cross:
					selector.Reset();
					flyCamera.transform.GetComponent<Camera>().cullingMask &= ~(1 << F.I.connectorLayer);
					break;
				default:
					break;
			}
			switch (mode)
			{ // open new mode

				case Mode.Terrain:
					terrainEditor.enabled = true;
					invisibleLevel.gameObject.SetActive(false);
					break;
				case Mode.Build:
					currentTilesPanel.gameObject.SetActive(true);
					break;
				case Mode.Connect:
					closingPathCo = StartCoroutine(CreateRacingPath());
					break;
				case Mode.TestDriveArrow:
					arrow = Instantiate(arrowModel);
					break;
				case Mode.Spline:
					OpenSplineMode();
					break;
				case Mode.Scalator:
					selector.Reset();
					break;
				case Mode.None:
					break;
				case Mode.SetCamera:
					cameraMenu.gameObject.SetActive(true);
					flyCamera.transform.GetComponent<Camera>().cullingMask |= 1 << F.I.cameraLayer;
					EnableAllCollidersAndMark(neverMark);
					break;
				case Mode.StuntZonesTool:
					flyCamera.transform.GetComponent<Camera>().cullingMask |= 1 << F.I.connectorLayer;
					EnableAllCollidersAndMark(isStuntZonePred);
					break;
				case Mode.Cross:
					flyCamera.transform.GetComponent<Camera>().cullingMask |= 1 << F.I.connectorLayer;
					break;
				default:
					break;
			}
			this.mode = mode;
		}
	}


	void EnableAllCollidersAndMark(Predicate<Connector> p)
	{
		for (int i = 0; i < placedTilesContainer.transform.childCount; ++i)
		{
			var tile = placedTilesContainer.transform.GetChild(i);
			for (int j = 1; j < tile.transform.childCount; ++j)
			{
				try
				{
					if(tile.transform.GetChild(j).TryGetComponent(out Connector c))
					{
						c.Colorize(p(c) ? Connector.red : Connector.blue);
						c.EnableColliderForStuntZoneMode();
					}
				}
				catch
				{
					int a = 1;
				}
			
			}
		}
	}
	void UnmarkAllAndDisableCollidersOfConnectedConnectors()
	{
		for (int i = 0; i < placedTilesContainer.transform.childCount; ++i)
		{
			var tile = placedTilesContainer.transform.GetChild(i);
			for (int j = 1; j < tile.transform.childCount; ++j)
			{
				if (tile.transform.GetChild(j).TryGetComponent(out Connector c))
				{
					c.Colorize(Connector.blue);
					c.DisableCollider();
				}
			}
		}
	}
	public void SwitchToTerrainEdit()
	{
		SwitchTo(Mode.Terrain);
	}
	public void SwitchToBuild()
	{
		SwitchTo(Mode.Build);
	}
	public void SwitchToScalator()
	{
		SwitchTo(Mode.Scalator);
	}
	public void SwitchToConnect()
	{
		SwitchTo(Mode.Connect);
	}
	public void SwitchToCamera()
	{
		SwitchTo(Mode.SetCamera);
	}
	public void ToggleSavePanel()
	{
		toolsPanel.SetActive(false);
		bool savePanelActive = !savePanel.gameObject.activeSelf;
		if (savePanelActive)
		{
			
			trackDifficultyDropdown.value = CalculateTrackDifficulty();
			carGroup = CalculatePreferredCarClass();
		}
		savePanel.gameObject.SetActive(savePanelActive);
		SwitchTo(Mode.None);
	}
	CarGroup CalculatePreferredCarClass()
	{
		if (isSkateParkToggle.isOn)
			return CarGroup.Aero;
		if (!PathValid())
			return CarGroup.Speed;
		float roadDist = 0;
		float gravelDist = 0;
		Transform startline = FindTileByName("startline");
		Connector begin = startline.GetChild(1).GetComponent<Connector>();
		Connector cur = begin.Opposite().connection;
		Vector3 lastPos = startline.transform.position;
		for (int i = 0; i < 10000; i++)
		{
			if (cur.transform.parent.name.Contains("dirt") || cur.transform.parent.name.Contains("sand"))
				gravelDist += Vector3.Distance(cur.transform.parent.position, lastPos);
			else
				roadDist += Vector3.Distance(cur.transform.parent.position, lastPos);
			lastPos = cur.transform.parent.position;

			if (cur == begin)
			{
				break;
			}

			if (i > 9000)
				Debug.LogError("i>9000");
			cur = cur.Opposite().connection;
		}
		float perc = avgDistBetweenRamps / (gravelDist + roadDist);
		float gravelPerc = gravelDist / roadDist;
		if (gravelPerc < .5f)
		{
			if (perc < .2f)
				return CarGroup.Aero;
			if (perc < .5f)
				return CarGroup.Speed;
			return CarGroup.Team;
		}
		else
		{
			if (perc < .5f)
				return CarGroup.Wild;
			else
				return CarGroup.Team;
		}
	}
	/// <summary> Returns track difficulty in range 0 to 17 </summary>
	int CalculateTrackDifficulty()
	{
		if (isSkateParkToggle.isOn || !PathValid())
			return 0;
		Transform startline = FindTileByName("startline");


		biggestPitPitDistance = 0;
		Transform pits = FindTileByName("pits");
		Connector begin, cur;
		Vector3 lastPos;
		float dist = 0;
		if (pits == null)
		{
			biggestPitPitDistance = RaceManager.I.racingPaths[0].path.length;
		}
		else
		{
			begin = pits.GetChild(1).GetComponent<Connector>();
			cur = begin.Opposite().connection;
			lastPos = pits.transform.position;
			dist = 0;
			for (int i = 0; i < 10000; i++)
			{
				dist += Vector3.Distance(cur.transform.parent.position, lastPos);
				lastPos = cur.transform.parent.position;

				if (cur.transform == pits && dist > biggestPitPitDistance)
				{
					biggestPitPitDistance = dist;
					dist = 0;
				}

				if (cur == begin)
				{
					if (dist > biggestPitPitDistance)
						biggestPitPitDistance = dist;
					break;
				}

				if (i > 9000)
					Debug.LogError("i>9000");
				cur = cur.Opposite().connection;
			}
		}

		begin = startline.GetChild(1).GetComponent<Connector>();
		cur = begin.Opposite().connection;
		int stuntZonesNr = 0;
		int maxSuccessiveHugeJumpTiles = 0;
		int successiveJumpTiles = 0;
		bool prevIsJump = false;
		for (int i = 0; i < 10000; i++)
		{
			if (prevIsJump)
			{
				if (cur.transform.parent.name.Contains("mid_long"))
					successiveJumpTiles++;
				else
				{
					if (successiveJumpTiles > maxSuccessiveHugeJumpTiles)
						maxSuccessiveHugeJumpTiles = successiveJumpTiles;
					successiveJumpTiles = 0;
				}
			}
			//Debug.DrawRay(cur.transform.parent.position, Vector3.up * 100, Color.green, 3);
			if (cur.isStuntZone)
			{
				stuntZonesNr++;
			}

			if (cur == begin)
			{
				break;
			}
			if (i > 9000)
				Debug.LogError("i>9000");

			prevIsJump = cur.transform.parent.name.Contains("mid_long");
			cur = cur.Opposite().connection;
		}
		avgDistBetweenRamps = biggestPitPitDistance / (1 + stuntZonesNr);
		Debug.Log(biggestPitPitDistance + " " + avgDistBetweenRamps);
		return Mathf.RoundToInt(Mathf.Clamp(
				(pits == null ? 1 : 0)
				+ maxSuccessiveHugeJumpTiles
				+ 8 * Mathf.InverseLerp(0, 7000, biggestPitPitDistance)
				+ 8 * Mathf.InverseLerp(0, 3000, avgDistBetweenRamps),
				1, 17));
	}
	public void ToggleToolsPanel()
	{
		savePanel.gameObject.SetActive(false);
		toolsPanel.SetActive(!toolsPanel.activeSelf);
		SwitchTo(Mode.None);
	}

	IEnumerator AnimateButton(Transform button)
	{
		float timer = 0;
		for (int i = 0; i < 10000; ++i)
		{
			if (timer > 0.5f)
				yield break;
			button.localScale = buttonAnimationCurve.Evaluate(timer) * Vector3.one;
			timer += Time.deltaTime;
			yield return null;
		}
	}
	public void SwitchCurrentPanelTo(GameObject panel)
	{
		currentTilesPanel.gameObject.SetActive(false);
		currentTilesPanel = panel.transform;
		panel.SetActive(true);
	}
	public void CloseEditor()
	{
		YouSurePanel.HidePanel();
		raceManager.BackToMenu(applyScoring: false);
	}
	public void SaveTrack()
	{
		if (savePanel.localizedNames.Any(n => n.Length < 3))
		{
			DisplayMessageFor(F.I.LocStr("Texts are too short or not translated"), 3);
			return;
		}

		TrackSavableData TRACK = new();
		TRACK.windExternal = windExternal;
		TRACK.windRandom = windRandom;
		TRACK.initialRotation = (int)initialRotationSlider.value;
		int stuntyCount = 0, loopCount = 0, jumpCount = 0, jumpyCount = 0, windyCount = 0,
				crossCount = 0, pitsCount = 0, icyCount = 0, sandyCount = 0, grassyCount = 0;
		string prevTileName = "";

		TRACK.tileNames = new List<string>();
		TRACK.tiles = new List<TileSavable>(placedTilesContainer.transform.childCount);
		for (int i = 0; i < placedTilesContainer.transform.childCount; ++i)
		{
			var tile = placedTilesContainer.transform.GetChild(i).GetComponent<Tile>();
			if (tile.placed)
			{
				int id = -1;
				for (int j = 0; j < TRACK.tileNames.Count; ++j)
				{
					if (TRACK.tileNames[j] == tile.transform.name)
						id = j;
				}
				if (id == -1)
				{
					TRACK.tileNames.Add(tile.transform.name);
					id = TRACK.tileNames.Count - 1;
				}

				if (stuntyCount < 10 && tile.transform.name.Contains("slope"))
					++stuntyCount;
				if (loopCount == 0 && tile.transform.name == "loop")
					++loopCount;
				if (jumpyCount < 5 && tile.transform.name.Contains("jump"))
					++jumpyCount;
				if (windyCount < 6
						&& (tile.transform.name.Contains("45") || tile.transform.name.Contains("90"))
								&& (prevTileName.Contains("45") || prevTileName.Contains("90")))
					++windyCount;
				if (crossCount < 4 && tile.transform.name == "crossing")
					++crossCount;
				if (pitsCount == 0 && tile.transform.name.Contains("pits"))
					++pitsCount;
				if (jumpCount == 0 && tile.transform.name.Contains("jump"))
					++jumpCount;
				if (icyCount == 0 && tile.transform.name.Contains("ice"))
					++icyCount;
				if (sandyCount < 10 && tile.transform.name.Contains("sand"))
					++sandyCount;
				if (grassyCount < 10 && tile.transform.name.Contains("dirt"))
					++grassyCount;

				TileSavable tSavable = new TileSavable();
				tSavable.name_id = id;
				tSavable.position = tile.transform.position;
				tSavable.rotation = tile.transform.localRotation;
				tSavable.spline = tile.GetComponent<TileSplineDeformer>()?.Data;
				tSavable.length = tSavable.spline != null ? 0 : tile.Length();
				tSavable.url = tile.url;
				tSavable.mirrored = tile.mirrored;
				if (tile.transform.childCount > 1 && tile.type == Tile.Type.Road)
				{ // set up connectors
					tSavable.connectors = new ConnectorSavable[tile.transform.childCount - 1];
					for (int j = 1; j < tile.transform.childCount; ++j)
					{
						var c = tile.transform.GetChild(j).GetComponent<Connector>();
						tSavable.connectors[j - 1] = new ConnectorSavable();
						tSavable.connectors[j - 1].isStuntZone = c.isStuntZone;
						tSavable.connectors[j - 1].cameraID = (c.trackCamera == null) ? -1 : c.trackCamera.transform.GetSiblingIndex();
						if (c.connection)
							tSavable.connectors[j - 1].connectionData = new Vector2Int(
									c.connection.transform.parent.GetSiblingIndex(),
									c.connection.transform.GetSiblingIndex()); // <- connector index as explicit child index
					}
				}
				TRACK.tiles.Add(tSavable);
				prevTileName = tile.transform.name;
			}
		}

		int camsLen = replayCamerasContainer.transform.childCount;
		TRACK.replayCams = new Vector3[camsLen];
		for (int i = 0; i < camsLen; ++i)
		{
			var cam = replayCamerasContainer.transform.GetChild(i).transform.position;
			TRACK.replayCams[i].Set(cam.x, cam.y, cam.z);
		}

		List<int> icons = new List<int>();
		if (stuntyCount >= 10)
			icons.Add(0); // as in F.I.IconNames
		if (loopCount >= 1)
			icons.Add(1);
		if (jumpyCount >= 5)
			icons.Add(2);
		if (windyCount >= 6)
			icons.Add(3);
		if (crossCount >= 4)
			icons.Add(4);
		if (pitsCount == 0)
			icons.Add(5);
		if (jumpCount == 0)
			icons.Add(6);
		if (icyCount > 0)
			icons.Add(7);
		if (sandyCount >= 10)
			icons.Add(8);
		if (grassyCount >= 10)
			icons.Add(9);


		TRACK.heights = GetHeightsmap();

		TrackHeader tHeader = new()
		{
			gameVersion = Application.version,
			unlocked = true,
			preferredCarClass = carGroup,
			difficulty = trackDifficultyDropdown.value,
			envir = F.I.tracks[F.I.s_trackName].envir,
			author = trackAuthorInputField.text,
			icons = icons.ToArray(),
			localizedDescriptions = new string[LocalizationSettings.AvailableLocales.Locales.Count],
			localizedNames = new string[LocalizationSettings.AvailableLocales.Locales.Count],
			records = new(),
			valid = PathValid(),
			isSkatePark = isSkateParkToggle.isOn
		};
		Array.Copy(savePanel.localizedDescriptions, tHeader.localizedDescriptions, savePanel.localizedDescriptions.Length);
		Array.Copy(savePanel.localizedNames, tHeader.localizedNames, savePanel.localizedNames.Length);

		if (!tHeader.valid)
		{
			DisplayMessageFor(F.I.LocStr("No racingline defined"), 3);
		}

		string trackName = tHeader.localizedNames[0];
		string JsonContent = JsonConvert.SerializeObject(tHeader, Formatting.Indented);
		string path = Path.Combine(F.I.tracksPath, trackName + ".track"); // .TRACK 
		File.WriteAllText(path, JsonContent);

		// save image
		path = Path.Combine(F.I.tracksPath, trackName + ".jpg"); // .JPG
		if (!File.Exists(path) || (File.Exists(path) && overwriteTrackPicture))
		{
			Texture2D tex = F.toTexture2D(renderTexture);
			File.WriteAllBytes(path, tex.EncodeToJPG(50));
		}
		
		// save track editor data
		JsonContent = JsonConvert.SerializeObject(TRACK);
		path = Path.Combine(F.I.tracksPath, trackName + ".data"); // .DATA
		File.WriteAllText(path, JsonContent);

		//serialize records aside from .track file
		JsonContent = JsonConvert.SerializeObject(tHeader.records, Formatting.Indented);
		path = Path.Combine(F.I.tracksPath, trackName + ".rec");    // .REC
		File.WriteAllText(path, JsonContent);

		if (!F.I.tracks.ContainsKey(trackName))
			F.I.tracks.Add(trackName, tHeader);
		else
			F.I.tracks[trackName] = tHeader;
		if (F.I.loadSelector) F.I.loadSelector.RefreshTrackImage(trackName);
	}
	public bool PathValid()
	{
		if (loadingTrack || !isPathClosed || racingLine == null || racingLine.Length <= 2 || !placedTilesContainer)
			return false;
		bool skate = isSkateParkToggle.isOn || F.I.gameMode == GameMode.Skate;
		int startlines = 0;
		foreach (Transform child in placedTilesContainer.transform)
		{
			Tile tile = child.GetComponent<Tile>();
			// The floating placement preview is not part of the saved track.
			if (!tile || !tile.placed) continue;
			if (child.name.Contains("startline") || (skate && child.name.Contains("startGround")))
				startlines++;
		}
		return startlines == 1;
	}
	public void SetVisibleInPictureMode(bool isVisible)
	{
		for (int i = 0; i < placedTilesContainer.transform.childCount; ++i)
		{
			var tile = placedTilesContainer.transform.GetChild(i);
			if (!tile.CompareTag(F.I.visibleInPictureModeTag))
				tile.gameObject.SetActive(isVisible);
		}
	}
	//HeightsSavableWrapper ConvertHeights(float[,] heights)
	//{
	//	int len = heights.GetLength(0);
	//	List<List<float>> list = new List<List<float>>(len);
	//	for(int y=0; y< len; ++y)
	//	{
	//		List<float> row = new List<float>(len);
	//		for(int x=0; x< len; ++x)
	//		{
	//			row.Add(heights[x, y]);
	//		}
	//		list.Add(row);
	//	}
	//	var wrapper = new HeightsSavableWrapper();
	//	wrapper.heights = list;
	//	return wrapper;
	//}
	//float[,] ConvertHeights(in HeightsSavableWrapper h)
	//{
	//	float[,] heights = new float[h.heights.Count, h.heights.Count];
	//	for (int y = 0; y < h.heights.Count; ++y)
	//	{
	//		for (int x = 0; x < h.heights.Count; ++x)
	//		{
	//			heights[x, y] = h.heights[y][x];
	//		}
	//	}
	//	return heights;
	//}
	public float[,] GetHeightsmap()
	{
		if (terrain != null)
		{
			var resXY = terrain.terrainData.heightmapResolution;
			var heights = terrain.terrainData.GetHeights(0, 0, resXY, resXY);
			foreach (var h in heights)
			{
				if (h != 0.5f)
					return heights;
			}
		}
		Debug.Log("Getting flat (null) hmap ");
		return null;
	}
	public void SetHeightsmap(ref float[,] hmap)
	{
		if (terrain != null)
		{
			if (hmap == null)
			{
				//Debug.Log("Setting flat (null) hmap");
				var resXY = terrain.terrainData.heightmapResolution;
				hmap = new float[resXY, resXY];

				for (int i = 0; i < resXY; i++)
				{
					for (int j = 0; j < resXY; j++)
					{
						hmap[i, j] = 0.5f;
					}
				}
			}
			terrain.terrainData.SetHeights(0, 0, hmap);
		}
	}
	public void ApplyEnvironmentLighting()
	{
		if (!F.I || string.IsNullOrEmpty(F.I.s_trackName) || !F.I.tracks.TryGetValue(F.I.s_trackName, out var track))
			return;

		var sun = raceManager.Sun;
		RenderSettings.fog = false;
		// Beyond the shadow distance the roof stops blocking directional light.
		// Enclosed maps use their own fixtures and the ambient lighting below.
		sun.enabled = track.envir != Envir.GER && track.envir != Envir.FRA;
		if (F.I.s_timeOfDay == TimeOfDay.Night)
		{
			RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
			RenderSettings.ambientIntensity = 0.25f;
			RenderSettings.ambientLight = new Color32(100, 98, 86, 255);
			sun.intensity = 0.25f;
			sun.color = Color.white;
			sun.transform.rotation = Quaternion.Euler(77.142f, 0f, 0f);
			return;
		}

		RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
		RenderSettings.ambientIntensity = 1f;
		RenderSettings.ambientSkyColor = new Color32(170, 192, 221, 255);
		RenderSettings.ambientEquatorColor = new Color32(148, 157, 170, 255);
		RenderSettings.ambientGroundColor = new Color32(105, 105, 107, 255);
		sun.color = new Color32(255, 254, 250, 255);
		sun.intensity = 1.35f;
		sun.transform.rotation = Quaternion.Euler(58f, -35f, 0f);
	}
	public void SetEnvirLights()
	{
		if (envir)
		{
			var bakedLighting = envir.GetComponent<EnvironmentBakedLighting>();
			if (bakedLighting) bakedLighting.SetNight(F.I.s_timeOfDay == TimeOfDay.Night);
			var lights = envir.transform.Find("Lights");
			if (lights != null)
				lights.gameObject.SetActive(F.I.s_timeOfDay == TimeOfDay.Night || (!F.I.s_inEditor
				&& new[] {Envir.FRA,Envir.GER}.Any(e => e == F.I.tracks[F.I.s_trackName].envir)));
		}
	}
	public void RemoveTrackLeftovers()
	{
		ClearConnectors();
		closingPathCo = null;
		SetPathClosed(false);
		stuntpointsContainer.Clear();
		replayCamsContainer.Clear();
		foreach (GameObject lineContainer in racingLineContainers)
			lineContainer.transform.DestroyAllChildren();
		if (skybox != null)
			Destroy(skybox);
		if (envir != null)
			DestroyImmediate(envir);
		if (terrain != null)
			DestroyImmediate(terrain.gameObject);
		for (int i = 0; i < placedTilesContainer.transform.childCount; ++i)
		{ // remove leftover tiles in container
			Destroy(placedTilesContainer.transform.GetChild(i).gameObject);
		}
		for (int i = 0; i < replayCamerasContainer.transform.childCount; ++i)
		{ // remove leftover replay cams in container
			Destroy(replayCamerasContainer.transform.GetChild(i).gameObject);
		}
		mergedTrackCollidersContainer.DestroyAllChildren();
	}
	public void GenerateMergedTrackColliders()
	{
		// Do not cook a single world-sized mesh: distant track sections need
		// their own local coordinates and collision acceleration structures.
		const float chunkSize = 256f;
		var chunks = new Dictionary<(int surface, Vector3Int cell), List<GameObject>>();
		for (int i = 0; i < placedTilesContainer.transform.childCount; ++i)
		{
			Tile tile = placedTilesContainer.transform.GetChild(i).GetComponent<Tile>();
			if (!tile || tile.type != Tile.Type.Road || !tile.mc || !tile.mc.sharedMesh) continue;
			tile.mc.enabled = true;
			int surface = tile.mc.GetComponent<GroundSurfaceInstance>().surfaceType;
			Vector3 center = tile.mc.bounds.center;
			var cell = new Vector3Int(Mathf.FloorToInt(center.x / chunkSize),
				Mathf.FloorToInt(center.y / chunkSize), Mathf.FloorToInt(center.z / chunkSize));
			var key = (surface, cell);
			if (!chunks.TryGetValue(key, out var objects))
				chunks[key] = objects = new List<GameObject>();
			objects.Add(tile.mc.gameObject);
		}
		foreach (Transform old in mergedTrackCollidersContainer) old.gameObject.SetActive(false);
		mergedTrackCollidersContainer.DestroyAllChildren();
		const MeshColliderCookingOptions cooking = MeshColliderCookingOptions.CookForFasterSimulation |
			MeshColliderCookingOptions.EnableMeshCleaning | MeshColliderCookingOptions.WeldColocatedVertices |
			MeshColliderCookingOptions.UseFastMidphase;
		foreach (var chunk in chunks)
		{
			Vector3 origin = (Vector3)chunk.Key.cell * chunkSize;
			Mesh mesh = new MeshCombiner().CombineObjects(chunk.Value, origin: origin);
			mesh.name = $"Track collision {chunk.Key.surface} {chunk.Key.cell}";
			if (mesh.vertexCount == 0 || mesh.triangles.Length < 3)
			{
				Destroy(mesh);
				continue; // Keep the original tile colliders if there is no usable geometry.
			}
			// Bake only after all merging/welding has finished, with exactly the
			// same options used by the collider. Runtime meshes are CPU-readable.
			Physics.BakeMesh(mesh.GetEntityId(), false, cooking);
			var merged = new GameObject(mesh.name);
			merged.transform.SetParent(mergedTrackCollidersContainer, true);
			merged.transform.SetPositionAndRotation(origin, Quaternion.identity);
			merged.layer = F.I.roadLayer;
			var collider = merged.AddComponent<MeshCollider>();
			collider.cookingOptions = cooking;
			collider.sharedMesh = mesh;
			merged.AddComponent<GroundSurfaceInstance>().surfaceType = chunk.Key.surface;
			if (collider.bounds.size.sqrMagnitude > 0)
			{
				foreach (var tile in chunk.Value) tile.GetComponent<MeshCollider>().enabled = false;
			}
			else
			{
				Debug.LogWarning($"[EditorPanel] Failed to create {mesh.name}; using original tile colliders.");
				merged.SetActive(false);
				Destroy(merged);
				Destroy(mesh);
			}
		}
	}
	public IEnumerator LoadTrack()
	{
		if (!initialized)
			Initialize();
		gameObject.SetActive(true);
		loadingTrack = true;
		isSkateParkToggle.isOn = F.I.tracks[F.I.s_trackName].isSkatePark;
		ApplyEnvironmentLighting();

		int skyboxNumber = F.I.skys[(int)F.I.tracks[F.I.s_trackName].envir];
		string envirName = F.I.tracks[F.I.s_trackName].envir.ToString();
		RemoveTrackLeftovers();
		skybox = Instantiate(Resources.Load<GameObject>("envirs/" + "sky" + skyboxNumber.ToString()));
		envir = Instantiate(Resources.Load<GameObject>("envirs/" + envirName));
		EnvironmentBakedLighting.Attach(envir, envirName);
		var terrainTr = envir.transform.Find("Terrain");
		if (terrainTr)
		{
			terrain = terrainTr.GetComponent<Terrain>();
		}

		terrainBtn.gameObject.SetActive(terrain != null);

		SetEnvirLights();

		string path = Path.Combine(F.I.tracksPath, F.I.s_trackName + ".data");

		terrainEditor.SetTerrain(terrain);

		invisibleLevel.localScale = F.I.invisibleLevelDimensions[(int)F.I.tracks[F.I.s_trackName].envir];

		savePanel.localizedNames = TrackHeader.EmptyLocStrArray("");
		savePanel.localizedDescriptions = TrackHeader.EmptyLocStrArray("");

		yield return null; // update containers

		if (!File.Exists(path))
		{
			if (F.I.s_trackName.Length > 3)
				Debug.LogWarning("No data file found, path:" + path);
			float[,] heights = null;
			SetHeightsmap(ref heights);
			loadingTrack = false;

			yield break;
		}

		string trackJson = File.ReadAllText(path);
		TrackSavableData TRACK = JsonConvert.DeserializeObject<TrackSavableData>(trackJson);
		Array.Copy(F.I.tracks[F.I.s_trackName].localizedNames, savePanel.localizedNames, LocalizationSettings.AvailableLocales.Locales.Count);
		Array.Copy(F.I.tracks[F.I.s_trackName].localizedDescriptions, savePanel.localizedDescriptions, LocalizationSettings.AvailableLocales.Locales.Count);

		trackAuthorInputField.text = F.I.tracks[F.I.s_trackName].author;

		trackDifficultyDropdown.value = F.I.tracks[F.I.s_trackName].difficulty;

		carGroup = F.I.tracks[F.I.s_trackName].preferredCarClass;

		windExternal = TRACK.windExternal;
		windRandom = TRACK.windRandom;
		initialRotationSlider.value = TRACK.initialRotation;
		SetInitialRotation();

		if (TRACK.replayCams != null)
		{
			foreach (var cam in TRACK.replayCams)
			{
				AddTrackCamera(cam);
			}
		}

		if (F.I.randomPavement || F.I.s_roadType == PavementType.Random)
			F.I.s_roadType = F.RandomRoadType();

		if (TRACK.tiles != null)
		{
			foreach (var tile in TRACK.tiles)
			{ // add tiles to scene
				InstantiateNewTile(TRACK.tileNames[tile.name_id], tile.length, tile.rotation, tile.position, tile.mirrored, tile.url);
				if (tile.spline != null)
				{
					var deformer = currentTile.gameObject.AddComponent<TileSplineDeformer>();
					if (!deformer.Apply(tile.spline, out var error))
						throw new InvalidDataException(error);
				}
				currentTile.SetPlaced();
			}

			for (int i = 0; i < TRACK.tiles.Count; ++i)
			{ // set up connectors properly
				Transform tile = placedTilesContainer.transform.GetChild(i);
				if (TRACK.tiles[i].connectors == null)
					continue;
				for (int j = 0; j < TRACK.tiles[i].connectors.Length; ++j)
				{
					if(tile.GetChild(1 + j).TryGetComponent<Connector>(out var c))
					{
						c.isStuntZone = TRACK.tiles[i].connectors[j].isStuntZone;

						if (TRACK.tiles[i].connectors[j].cameraID != -1)
						{
							c.SetCamera(replayCamerasContainer.transform.
									GetChild(TRACK.tiles[i].connectors[j].cameraID).GetComponent<TrackCamera>());
						}

						if (TRACK.tiles[i].connectors[j].connectionData != Vector2Int.zero)
						{
							var cData = TRACK.tiles[i].connectors[j].connectionData;
							c.connection = placedTilesContainer.transform.GetChild(cData.x).GetChild(cData.y).GetComponent<Connector>();
							c.DisableCollider();
						}
					}
				}
			}
		}
		currentTile = null;

		windExternal = TRACK.windExternal;
		windRandom = TRACK.windRandom;
		WindExtX.value = windExternal.x / maxWind;
		WindExtZ.value = windExternal.z / maxWind;
		WindRanX.value = windRandom.x / maxWind;
		WindRanZ.value = windRandom.z / maxWind;
		ApplyWindToCloths();
		SetHeightsmap(ref TRACK.heights);
		SwitchToConnect();
		if(!F.I.s_inEditor)
			GenerateMergedTrackColliders();
	}
	public void OpenLoadTrackFileBrowser()
	{
		StartCoroutine(OpenLoadTrackFileBrowserCo());
	}
	IEnumerator OpenLoadTrackFileBrowserCo()
	{
		if (savePanel.gameObject.activeSelf || toolsPanel.activeSelf)
			yield break;

		FileBrowser.SetFilters(false, new FileBrowser.Filter("track", ".track"));
		yield return FileBrowser.WaitForLoadDialog(FileBrowser.PickMode.Files, false, F.I.tracksPath, null, F.I.LocStr("Select track.."), F.I.LocStr("LOAD"));

		if (FileBrowser.Success)
		{
			string filepath = FileBrowser.Result[0];
			if (filepath.Length > 0)
			{
				string newTrackName = Path.GetFileNameWithoutExtension(filepath);
				if (F.I.tracks.ContainsKey(newTrackName))
				{
					F.I.s_trackName = newTrackName;
					StartCoroutine(LoadTrack());
				}
			}
		}
	}
	public void RemoveUnityOfRoadMeshes()
	{
		if (unityRoadMesh != null)
			unityRoadMesh.SetActive(false);

		//for (int i = 0; i < placedTilesContainer.transform.childCount; ++i)
		//{
		//	var tileTr = placedTilesContainer.transform.GetChild(i);
		//	if (tileTr.gameObject.layer == F.I.roadLayer)
		//	{
		//		tileTr.GetComponent<Tile>().mc.enabled = true;
		//	}
		//}
	}
	public void GenerateUnityOfRoadMeshes()
	{
		List<CombineInstance> CIs = new(placedTilesContainer.transform.childCount);

		for (int i = 0; i < placedTilesContainer.transform.childCount; ++i)
		{
			var tileTr = placedTilesContainer.transform.GetChild(i);
			if (tileTr.gameObject.layer == F.I.roadLayer)
			{
				CIs.Add(new CombineInstance()
				{
					mesh = tileTr.GetComponent<Tile>().mc.sharedMesh,
					transform = tileTr.localToWorldMatrix
				});
				//tileTr.GetComponent<Tile>().mc.enabled = false;
			}
		}
		if (unityRoadMesh == null)
		{
			unityRoadMesh = new GameObject("unityRoadMesh");
			unityRoadMesh.AddComponent<MeshCollider>();
			unityRoadMesh.layer = F.I.roadLayer;
		}

		Mesh mesh = new();
		mesh.CombineMeshes(CIs.ToArray());
		unityRoadMesh.GetComponent<MeshCollider>().sharedMesh = mesh;
		unityRoadMesh.SetActive(true);
	}
	public void ToFreeRoamButton()
	{
		SwitchTo(Mode.TestDriveArrow);
	}
	public void ToValidate()
	{
		SwitchTo(Mode.None);
		F.I.s_laps = 3;
		F.I.s_cpuRivals = 3;
		F.I.s_raceType = RaceType.Race;
		string trackName = savePanel.localizedNames[(int)F.I.playerData.language];
		if (trackName.Length == 3)
		{
			DisplayMessageFor(F.I.LocStr("Save track!"), 2);
			return;
		}
		if (isPathClosed)
		{
			flyCamera.enabled = false;
			raceManager.StartRace();
		}
		else
		{
			DisplayMessageFor(F.I.LocStr("Racingline isn't closed!"), 2);
			return;
		}
	}


}
