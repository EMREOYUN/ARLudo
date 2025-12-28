using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using TMPro;

public class GameManager : MonoBehaviour
{
    public GameObject dubby;
    public GameObject diceObject;
    public GameObject mapPoints;
    public GameObject housePoints;
    private GameObject[] mapPointArray;
    private GameObject[] housePointsArray;

    public GameObject pawns;
    private GameObject[] greenPawns;
    private GameObject[] redPawns;
    private GameObject[] bluePawns;
    private GameObject[] yellowPawns;

    public GameObject turnIndicatorPanel;
    public Image turnIndicatorImage;
    public GameObject rollDiceButton;

    // Sprites for each house — assign in inspector or place under Resources/Textures and they'll be loaded at runtime
    public Sprite spriteGryffindor;
    public Sprite spriteRavenclaw;
    public Sprite spriteHufflepufs;
    public Sprite spriteSlytherin;

    public AudioSource music;
    public AudioSource sfxDiceRoll;
    public AudioSource sfxPawnMove;

    public GameObject endGamePanel;

    // Store initial world positions of each pawn at game start. Indexed by [team][pieceIndex].
    // This will be populated once in Awake and never modified during gameplay.
    private Vector3[][] initialPawnPositions = new Vector3[4][];

    private int greenSliderStart = 20; //T1
    private int redSliderStart = 31; //T0
    private int blueSliderStart = 9; //T2
    private int yellowSliderStart = 42; //T3

    private int greenSliderStop = 16;
    private int redSliderStop = 27;
    private int blueSliderStop = 5;
    private int yellowSliderStop = 38;

    private int greenHomeStart = 43;
    private int redHomeStart = 10;
    private int blueHomeStart = 32;
    private int yellowHomeStart = 21;

    private int greenHome = 2;
    private int redHome = 13;
    private int blueHome = 35;
    private int yellowHome = 24;

    // -1 = waiting/home area (off-board)
    // internal house slots per-team are encoded as negative values:
    // -11 -> house slot 0, -12 -> slot 1, -13 -> slot 2, -14 -> slot 3 (per team; team index is stored by the outer array)
    private int[][] teamPieceLocations = new int[4][]
    {
        new int[4] { -1, -1, -1, -1 }, // Team 0 pieces (red)
        new int[4] { -1, -1, -1, -1 }, // Team 1 pieces (green)
        new int[4] { -1, -1, -1, -1 }, // Team 2 pieces (blue)
        new int[4] { -1, -1, -1, -1 }  // Team 3 pieces (yellow)
    };

    private int playerTeam = 0;
    private int currentTurn = 0;

    private const int MapPointCount = 44;

    // number of internal home slots per team
    private const int InternalHomeSlots = 4;

    // Tracks pawns currently being animated so we don't start duplicate coroutines
    private readonly HashSet<GameObject> movingPawns = new HashSet<GameObject>();

    // --- Selection / raycast / highlight state ---
    private readonly HashSet<GameObject> highlightedPawns = new HashSet<GameObject>();

    // Store original renderer state per pawn so highlights can be restored reliably (supports multiple child renderers and different shader property names)
    private readonly Dictionary<GameObject, List<RendererState>> originalRendererStates = new Dictionary<GameObject, List<RendererState>>();
    private Color highlightColor = Color.yellow;

    private bool awaitingSelection = false;
    private int selectionDiceRoll = 0;
    private bool selectionMustMoveOut = false;

    // Dubby rotation coroutine handle
    private Coroutine dubbyRotateCoroutine;

    // Dice rotation coroutine handle (to avoid overlapping animations)
    private Coroutine diceRotateCoroutine;

    // Game ended flag
    private bool gameEnded = false;

    // When true, move animations are running (player or bot). Used to hide roll UI and prevent turn changes until complete.
    private bool isAnimatingMoves = false;

    // Helper class to remember renderer materials' important properties so we can restore them later
    private class RendererState
    {
        public Renderer renderer;
        public bool hasColorProp;
        public Color color;
        public bool hasBaseColorProp;
        public Color baseColor;
        public bool hadEmissionKeyword;
        public Color emissionColor;
    }

    private void Awake()
    {
        // Ensure music plays continuously if assigned
        if (music != null)
        {
            music.loop = true;
            if (!music.isPlaying)
                music.Play();
        }

        if (endGamePanel != null)
            endGamePanel.SetActive(false);

        // Prepare array of expected size
        mapPointArray = new GameObject[MapPointCount];

        if (mapPoints == null)
        {
            Debug.LogError("mapPoints (parent GameObject) is not assigned in the inspector.");
            return;
        }

        // Iterate children and place them into the array by parsing "MapPoint (x)" names.
        for (int i = 0; i < mapPoints.transform.childCount; i++)
        {
            Transform child = mapPoints.transform.GetChild(i);
            string name = child.name;
            int id = -1;

            int open = name.LastIndexOf('(');
            int close = name.LastIndexOf(')');
            if (open >= 0 && close > open)
            {
                string num = name.Substring(open + 1, close - open - 1);
                if (!int.TryParse(num, out id))
                {
                    id = -1;
                }
            }

            if (id >= 0 && id < MapPointCount)
            {
                if (mapPointArray[id] != null)
                    Debug.LogWarning($"Duplicate map point id {id} found on '{name}'. Existing entry will be kept.");
                else
                    mapPointArray[id] = child.gameObject;
            }
            else if (id >= 1 && id <= MapPointCount)
            {
                // If naming uses 1..44, map to 0..43
                int idx = id - 1;
                if (mapPointArray[idx] != null)
                    Debug.LogWarning($"Duplicate map point id {id} (adjusted to index {idx}) found on '{name}'. Existing entry will be kept.");
                else
                {
                    mapPointArray[idx] = child.gameObject;
                    Debug.LogWarning($"Map point name '{name}' used 1-based id. Assigned to index {idx}.");
                }
            }
            else
            {
                Debug.LogWarning($"Could not parse map point id from child name '{name}'. Child will be ignored.");
            }
        }

        // Report any missing indices so you can fix naming or hierarchy in editor
        for (int i = 0; i < MapPointCount; i++)
        {
            if (mapPointArray[i] == null)
                Debug.LogWarning($"No map point assigned for index {i} (expected 'MapPoint ({i})' or 'MapPoint ({i+1})').");
        }

        // --- House points population (internal home spots) ---
        // Houses are expected under `housePoints` with names starting:
        // "RavenclawHousePoint" (blue team), "SlytherinHousePoint" (green team),
        // "GryffindorHousePoint" (red team), "HufflepuffHousePoint" (yellow team)
        // Each house child should be named like "RavenclawHousePoint (0)" .. "(3)".
        int houseSlotsTotal = 4 * InternalHomeSlots; // 4 teams * slots
        housePointsArray = new GameObject[houseSlotsTotal];
        if (housePoints == null)
        {
            Debug.LogWarning("housePoints (parent GameObject) is not assigned in the inspector. Internal home visuals will be unavailable.");
        }
        else
        {
            // First, try to place house children by detecting the house prefix and the (x) index.
            for (int i = 0; i < housePoints.transform.childCount; i++)
            {
                Transform child = housePoints.transform.GetChild(i);
                string name = child.name.Trim();
                int teamIndex = -1;

                if (name.StartsWith("RavenclawHousePoint", System.StringComparison.OrdinalIgnoreCase))
                    teamIndex = 2; // blue team
                else if (name.StartsWith("SlytherinHousePoint", System.StringComparison.OrdinalIgnoreCase))
                    teamIndex = 1; // green team
                else if (name.StartsWith("GryffindorHousePoint", System.StringComparison.OrdinalIgnoreCase))
                    teamIndex = 0; // red team
                else if (name.StartsWith("HufflepuffHousePoint", System.StringComparison.OrdinalIgnoreCase))
                    teamIndex = 3; // yellow team

                int slot = -1;
                int open = name.LastIndexOf('(');
                int close = name.LastIndexOf(')');
                if (open >= 0 && close > open)
                {
                    string num = name.Substring(open + 1, close - open - 1);
                    if (!int.TryParse(num, out slot))
                        slot = -1;
                }

                if (teamIndex >= 0 && slot >= 0 && slot < InternalHomeSlots)
                {
                    int globalIndex = teamIndex * InternalHomeSlots + slot;
                    if (housePointsArray[globalIndex] != null)
                        Debug.LogWarning($"Duplicate house point for team {teamIndex} slot {slot} at '{name}'. Existing entry will be kept.");
                    else
                        housePointsArray[globalIndex] = child.gameObject;
                }
                else
                {
                    // not matching naming scheme — leave for fallback
                    Debug.LogWarning($"Unrecognized or unparsable house child name '{name}'. It will be used as fallback if needed.");
                }
            }

            // Fallback: fill any remaining null slots sequentially from children (preserve previous behavior)
            int fillPtr = 0;
            for (int i = 0; i < housePointsArray.Length; i++)
            {
                if (housePointsArray[i] != null) continue;
                // find next child that is not already assigned
                while (fillPtr < housePoints.transform.childCount)
                {
                    var candidate = housePoints.transform.GetChild(fillPtr).gameObject;
                    bool alreadyAssigned = false;
                    for (int j = 0; j < housePointsArray.Length; j++)
                        if (housePointsArray[j] == candidate) { alreadyAssigned = true; break; }
                    fillPtr++;
                    if (!alreadyAssigned)
                    {
                        housePointsArray[i] = candidate;
                        break;
                    }
                }
                if (housePointsArray[i] == null)
                {
                    Debug.LogWarning($"House point slot {i} could not be assigned — check children under housePoints.");
                }
            }

            // Sanity check
            for (int i = 0; i < housePointsArray.Length; i++)
            {
                if (housePointsArray[i] == null)
                    Debug.LogWarning($"Final housePointsArray[{i}] is null. Expected a GameObject for internal home slot.");
            }
        }

        // --- Pawns assignment ---
        if (pawns == null)
        {
            Debug.LogError("pawns (parent GameObject) is not assigned in the inspector.");
            return;
        }

        var greenList = new List<GameObject>();
        var redList = new List<GameObject>();
        var blueList = new List<GameObject>();
        var yellowList = new List<GameObject>();

        for (int i = 0; i < pawns.transform.childCount; i++)
        {
            Transform child = pawns.transform.GetChild(i);
            string name = child.name;

            if (name.StartsWith("snakePawn_lowpoly", System.StringComparison.OrdinalIgnoreCase))
            {
                greenList.Add(child.gameObject);
            }
            else if (name.StartsWith("lionPawn_lowpoly", System.StringComparison.OrdinalIgnoreCase))
            {
                redList.Add(child.gameObject);
            }
            else if (name.StartsWith("eaglePawn_lowpoly", System.StringComparison.OrdinalIgnoreCase))
            {
                blueList.Add(child.gameObject);
            }
            else if (name.StartsWith("badgerPawn_lowpoly", System.StringComparison.OrdinalIgnoreCase))
            {
                yellowList.Add(child.gameObject);
            }
            else
            {
                Debug.LogWarning($"Unrecognized pawn name '{name}' — child will be ignored for team assignment.");
            }
        }

        greenPawns = greenList.ToArray();
        redPawns = redList.ToArray();
        bluePawns = blueList.ToArray();
        yellowPawns = yellowList.ToArray();

        Debug.Log($"Pawns assigned: Green={greenPawns.Length}, Red={redPawns.Length}, Blue={bluePawns.Length}, Yellow={yellowPawns.Length}");

        // Populate initial pawn positions (world space) from hierarchy
        for (int team = 0; team < 4; team++)
        {
            initialPawnPositions[team] = new Vector3[4];
            for (int pieceIndex = 0; pieceIndex < 4; pieceIndex++)
            {
                GameObject pawn = null;
                switch (team)
                {
                    case 0: if (pieceIndex < redPawns.Length) pawn = redPawns[pieceIndex]; break;
                    case 1: if (pieceIndex < greenPawns.Length) pawn = greenPawns[pieceIndex]; break;
                    case 2: if (pieceIndex < bluePawns.Length) pawn = bluePawns[pieceIndex]; break;
                    case 3: if (pieceIndex < yellowPawns.Length) pawn = yellowPawns[pieceIndex]; break;
                }
                if (pawn != null)
                    initialPawnPositions[team][pieceIndex] = pawn.transform.position;
                else
                    initialPawnPositions[team][pieceIndex] = Vector3.zero;
            }
        }

        Debug.Log("Initial pawn positions recorded.");

        // Ensure dubby is aligned to the current turn at startup (instant)
        if (dubby != null)
        {
            SetDubbyRotationImmediate(currentTurn);
        }

        // Update UI turn indicator at startup
        UpdateTurnIndicator(currentTurn);
    }

    private void UpdateTurnIndicator(int team)
    {
        if (turnIndicatorPanel == null)
            return;

        // Try to find a TextMeshProUGUI child for the label
        TextMeshProUGUI tmpText = turnIndicatorPanel.GetComponentInChildren<TextMeshProUGUI>();
        // Fallback: try to find a regular Text if TMP not present (not required but safe)
        // Note: using TMPro primarily as requested

        // Ensure sprites are loaded from Resources if not assigned in inspector
        if (spriteGryffindor == null)
            spriteGryffindor = Resources.Load<Sprite>("Textures/Gryffindor");
        if (spriteRavenclaw == null)
            spriteRavenclaw = Resources.Load<Sprite>("Textures/Ravenclaw");
        if (spriteHufflepufs == null)
            spriteHufflepufs = Resources.Load<Sprite>("Textures/Hufflepufs");
        if (spriteSlytherin == null)
            spriteSlytherin = Resources.Load<Sprite>("Textures/Slytherin");

        Color col = Color.white;
        string text = "";
        Sprite spr = null;

        switch (team)
        {
            case 0: // Red - Gryffindor
                col = Color.red;
                text = "Gryffindor's Turn";
                spr = spriteGryffindor;
                break;
            case 1: // Green - Slytherin
                col = Color.green;
                text = "Slytherin's Turn";
                spr = spriteSlytherin;
                break;
            case 2: // Blue - Ravenclaw
                col = Color.blue;
                text = "Ravenclaw's Turn";
                spr = spriteRavenclaw;
                break;
            case 3: // Yellow - Hufflepufs
                col = Color.yellow;
                text = "Hufflepufs's Turn";
                spr = spriteHufflepufs;
                break;
            default:
                text = "";
                break;
        }

        // Apply text color
        if (tmpText != null)
        {
            tmpText.text = text;
            tmpText.color = col;
        }
        else
        {
            // Try to find a UnityEngine.UI.Text if TMP not present
            var uiText = turnIndicatorPanel.GetComponentInChildren<UnityEngine.UI.Text>();
            if (uiText != null)
            {
                uiText.text = text;
                uiText.color = col;
            }
        }

        // Apply indicator image sprite and tint
        if (turnIndicatorImage != null)
            if (spr != null)
                turnIndicatorImage.sprite = spr;
    }

    private void Update()
    {
        // Update roll button visibility every frame
        UpdateRollButtonVisibility();

        // Handle selection clicks when awaiting selection using the new Input System (mouse + touch)
        if (awaitingSelection)
        {
            bool pressed = false;
            Vector2 screenPos = Vector2.zero;

            // Mouse input
            var mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame)
            {
                pressed = true;
                screenPos = mouse.position.ReadValue();
            }
            else
            {
                // Touch input (iterate touches and pick first that began this frame)
                var touchDevice = Touchscreen.current;
                if (touchDevice != null)
                {
                    foreach (var t in touchDevice.touches)
                    {
                        if (t.press.wasPressedThisFrame)
                        {
                            pressed = true;
                            screenPos = t.position.ReadValue();
                            break;
                        }
                    }
                }
            }

            if (pressed)
            {
                Debug.Log($"Selection click at {screenPos}, awaitingSelection={awaitingSelection}, highlightedCount={highlightedPawns.Count}, selectionDiceRoll={selectionDiceRoll}, selectionMustMoveOut={selectionMustMoveOut}");
                var cam = Camera.main;
                if (cam != null)
                {
                    Ray ray = cam.ScreenPointToRay(screenPos);
                    if (Physics.Raycast(ray, out RaycastHit hit, 100f))
                    {
                        Debug.Log($"Raycast hit {hit.collider.gameObject.name}");
                        GameObject clicked = GetPawnRootFromHit(hit.collider.gameObject);
                        Debug.Log($"Resolved clicked pawn root: {(clicked!=null?clicked.name:"null")} ");
                        if (clicked != null && highlightedPawns.Contains(clicked))
                        {
                            if (TryFindPawn(clicked, out int team, out int pieceIndex))
                            {
                                Debug.Log($"Player selected pawn team={team} index={pieceIndex} for dice={selectionDiceRoll}");
                                ExecuteMove(team, pieceIndex, selectionDiceRoll);
                            }
                            else
                            {
                                Debug.Log("TryFindPawn failed for clicked object");
                            }
                        }
                        else
                        {
                            // Click/touch outside selectable pawns: keep selection active and ignore the click
                            Debug.Log("Clicked object is not a highlighted pawn — selection remains active.");
                        }
                    }
                }
            }

            // Cancel selection with Escape (keyboard)
            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
            {
                ClearHighlights();
                awaitingSelection = false;
            }
        }
    }

    private void UpdateRollButtonVisibility()
    {
        if (rollDiceButton == null) return;
        bool shouldShow = !gameEnded && (currentTurn == playerTeam) && diceRotateCoroutine == null && !awaitingSelection && !isAnimatingMoves;
        if (rollDiceButton.activeSelf != shouldShow)
            rollDiceButton.SetActive(shouldShow);
    }

    // helper: climb up transforms to find a GameObject that matches a pawn root
    private GameObject GetPawnRootFromHit(GameObject hitObj)
    {
        Transform t = hitObj.transform;
        while (t != null)
        {
            if (IsPawnRoot(t.gameObject))
                return t.gameObject;
            t = t.parent;
        }
        return null;
    }

    private bool IsPawnRoot(GameObject go)
    {
        if (go == null) return false;
        return ArrayContains(redPawns, go) || ArrayContains(greenPawns, go) || ArrayContains(bluePawns, go) || ArrayContains(yellowPawns, go);
    }

    private bool ArrayContains(GameObject[] arr, GameObject value)
    {
        if (arr == null) return false;
        for (int i = 0; i < arr.Length; i++)
            if (arr[i] == value) return true;
        return false;
    }

    private bool TryFindPawn(GameObject pawnObj, out int team, out int pieceIndex)
    {
        team = -1;
        pieceIndex = -1;
        if (ArrayContains(redPawns, pawnObj))
        {
            team = 0;
            pieceIndex = IndexOf(redPawns, pawnObj);
            return true;
        }
        if (ArrayContains(greenPawns, pawnObj))
        {
            team = 1;
            pieceIndex = IndexOf(greenPawns, pawnObj);
            return true;
        }
        if (ArrayContains(bluePawns, pawnObj))
        {
            team = 2;
            pieceIndex = IndexOf(bluePawns, pawnObj);
            return true;
        }
        if (ArrayContains(yellowPawns, pawnObj))
        {
            team = 3;
            pieceIndex = IndexOf(yellowPawns, pawnObj);
            return true;
        }
        return false;
    }

    private int IndexOf(GameObject[] arr, GameObject value)
    {
        for (int i = 0; i < arr.Length; i++)
            if (arr[i] == value) return i;
        return -1;
    }

    public void RollDice()
    {
        if (gameEnded) return;
        if (playerTeam != currentTurn)
        {
            Debug.Log("It's not the player's turn.");
            return;
        }
        int diceRoll = Random.Range(1, 7);

        // hide roll button immediately when player starts a roll
        if (rollDiceButton != null)
            rollDiceButton.SetActive(false);

        // play dice SFX
        if (sfxDiceRoll != null && sfxDiceRoll.clip != null)
        {
            Vector3 pos = Camera.main != null ? Camera.main.transform.position : Vector3.zero;
            AudioSource.PlayClipAtPoint(sfxDiceRoll.clip, pos);
        }

        // start dice animation then run logic
        if (diceRotateCoroutine != null)
            StopCoroutine(diceRotateCoroutine);
        diceRotateCoroutine = StartCoroutine(AnimateDiceAndThenCheck(diceRoll));
    }

    // Animate dice: random spin 0.5s, then rotate to final face orientation and call checkValidPieces
    private IEnumerator AnimateDiceAndThenCheck(int diceRoll)
    {
        if (diceObject == null)
        {
            // no dice visual: immediately run logic
            checkValidPieces(diceRoll);
            yield break;
        }

        // realistic toss/spin for 0.5s
        float spinDuration = 0.5f;
        float t = 0f;

        // capture start transforms
        Quaternion startRot = diceObject.transform.localRotation;
        Vector3 startPos = diceObject.transform.localPosition;

        // initial randomized parameters to make spin feel physical
        Vector3 initialAxis = Random.onUnitSphere;
        Vector3 finalAxis = Random.onUnitSphere;
        float initialSpeed = Random.Range(800f, 1200f); // deg/s
        float minResidualSpeed = 60f;
        float jitter = 40f; // small jitter in degrees for added realism
        float bobAmplitude = 0.18f; // vertical bob amplitude in local units

        while (t < spinDuration)
        {
            t += Time.deltaTime;
            float normalized = Mathf.Clamp01(t / spinDuration);

            // speed decays smoothly (easing out)
            float ease = 1f - Mathf.SmoothStep(0f, 1f, normalized);
            float currentSpeed = Mathf.Max(minResidualSpeed, initialSpeed * ease);

            // axis slowly drifts to another random axis for variety
            Vector3 currentAxis = Vector3.Slerp(initialAxis, finalAxis, normalized);

            // apply rotation for this frame
            diceObject.transform.Rotate(currentAxis, currentSpeed * Time.deltaTime, Space.Self);

            // small smooth jitter to avoid perfectly uniform spin
            Quaternion jitterQ = Quaternion.Euler(Random.onUnitSphere * (jitter * ease) * Time.deltaTime);
            diceObject.transform.localRotation = diceObject.transform.localRotation * jitterQ;

            // vertical bob that decays as spin slows
            float bob = Mathf.Sin(normalized * Mathf.PI * 2f) * bobAmplitude * ease;
            diceObject.transform.localPosition = startPos + Vector3.up * bob;

            yield return null;
        }

        // reset local position to original before aligning face
        diceObject.transform.localPosition = startPos;

        // determine final Euler for the dice face (local rotation)
        Vector3 targetEuler = EulerForDiceValue(diceRoll);

        // animate rotation to the exact desired orientation
        Quaternion start = diceObject.transform.localRotation;
        Quaternion target = Quaternion.Euler(targetEuler);
        float rotateToFaceDuration = 0.35f;
        float elapsed = 0f;
        while (elapsed < rotateToFaceDuration)
        {
            elapsed += Time.deltaTime;
            float tt = Mathf.Clamp01(elapsed / rotateToFaceDuration);
            diceObject.transform.localRotation = Quaternion.Slerp(start, target, tt);
            yield return null;
        }
        diceObject.transform.localRotation = target;

        // small pause to let player see the result
        yield return new WaitForSeconds(0.1f);

        // clear coroutine handle then call logic
        diceRotateCoroutine = null;
        checkValidPieces(diceRoll);
    }

    // maps dice value (1..6) to Euler angles requested by user
    private Vector3 EulerForDiceValue(int value)
    {
        switch (value)
        {
            case 1: return new Vector3(-90f, 0f, 0f);
            case 2: return new Vector3(0f, 0f, 0f);
            case 3: return new Vector3(0f, 0f, -90f);
            case 4: return new Vector3(0f, 0f, 90f);
            case 5: return new Vector3(0f, 0f, 180f);
            case 6: return new Vector3(90f, 0f, 0f);
            default: return Vector3.zero;
        }
    }

    private void checkValidPieces(int diceRoll)
    {
        if (gameEnded) return;
        Debug.Log($"checkValidPieces called for team={playerTeam} diceRoll={diceRoll}");
         if (diceRoll == 6)
         {
            if (teamPieceLocations[playerTeam][0] == -1 &&
                teamPieceLocations[playerTeam][1] == -1 &&
                teamPieceLocations[playerTeam][2] == -1 &&
                teamPieceLocations[playerTeam][3] == -1)
            {
                Debug.Log("Player " + playerTeam + " has all pieces in home. Take it out one of them");
                // Animate the forced single-step out but preserve the extra-turn since original roll was 6
                StartCoroutine(AnimateMoveSteps(playerTeam, 0, 1, 6));
            }
            else if (teamPieceLocations[playerTeam][0] == -1 ||
                teamPieceLocations[playerTeam][1] == -1 ||
                teamPieceLocations[playerTeam][2] == -1 ||
                teamPieceLocations[playerTeam][3] == -1)
            {
                // Allow taking out pieces AND also allow selecting on-board pieces that can move
                Debug.Log("Player " + playerTeam + " can move a piece out of home or move an on-board piece.");
                selectPiece(true, diceRoll);
            }
            else
            {
                // All pieces are on the board; only allow selection if at least one can actually move diceRoll steps
                // considering same-team blocking.
                if (!canAnyPieceMove(playerTeam, diceRoll))
                {
                    Debug.Log("Player " + playerTeam + " has no piece that can move " + diceRoll + " steps. Ending turn.");
                    endTurn();
                }
                else
                {
                    Debug.Log("Player " + playerTeam + " has all pieces on the board. Choose a piece to move " + diceRoll + " steps.");
                    selectPiece(false, diceRoll);
                }
            }
        }
        else
        {
            if (teamPieceLocations[playerTeam][0] == -1 &&
                teamPieceLocations[playerTeam][1] == -1 &&
                teamPieceLocations[playerTeam][2] == -1 &&
                teamPieceLocations[playerTeam][3] == -1)
            {
                Debug.Log("Player " + playerTeam + " has all pieces in home. Cannot move.");
                endTurn();
            }
            else
            {
                // Only allow selection if at least one on-board piece can move diceRoll steps.
                if (!canAnyPieceMove(playerTeam, diceRoll))
                {
                    Debug.Log("Player " + playerTeam + " has no piece that can move " + diceRoll + " steps. Ending turn.");
                    endTurn();
                }
                else
                {
                    Debug.Log("Player " + playerTeam + " can move a piece " + diceRoll + " steps.");
                    selectPiece(false, diceRoll);
                }
            }
        }
    }

    private void selectPiece(bool mustMoveOut, int diceRoll)
    {
        Debug.Log("Selecting piece for team " + playerTeam + ", mustMoveOut: " + mustMoveOut + ", diceRoll: " + diceRoll);

        ClearHighlights();

        // Build list of selectable pawns for current player
        GameObject[] teamPawns = playerTeam switch
        {
            0 => redPawns,
            1 => greenPawns,
            2 => bluePawns,
            3 => yellowPawns,
            _ => null
        };

        if (teamPawns == null)
        {
            Debug.LogWarning("No pawn array for playerTeam " + playerTeam);
            endTurn();
            return;
        }

        for (int pieceIndex = 0; pieceIndex < 4 && pieceIndex < teamPawns.Length; pieceIndex++)
        {
            GameObject pawn = teamPawns[pieceIndex];
            if (pawn == null) continue;

            int pos = teamPieceLocations[playerTeam][pieceIndex];

            // If mustMoveOut and piece in home (-1) and diceRoll==6, allow taking out if destination not blocked by own team.
            if (mustMoveOut && pos == -1 && diceRoll == 6)
            {
                int? dest = GetDestinationId(playerTeam, pos, diceRoll);
                if (dest.HasValue && !IsOccupiedByOwnTeam(playerTeam, dest.Value))
                    HighlightPawn(pawn);
                continue;
            }

            // For on-board pieces, check movement availability and whether destination is blocked by same-team
            if (pos != -1)
            {
                int? dest = GetDestinationId(playerTeam, pos, diceRoll);
                if (dest.HasValue && !IsOccupiedByOwnTeam(playerTeam, dest.Value))
                {
                    HighlightPawn(pawn);
                }
            }
        }

        // If nothing highlighted then no valid moves — end turn
        if (highlightedPawns.Count == 0)
        {
            Debug.Log("No selectable pawns for player " + playerTeam + " with roll " + diceRoll);
            endTurn();
            return;
        }

        // Enter selection mode
        awaitingSelection = true;
        selectionDiceRoll = diceRoll;
        selectionMustMoveOut = mustMoveOut;
        Debug.Log($"Selection mode entered: awaitingSelection={awaitingSelection}, selectionDiceRoll={selectionDiceRoll}, selectionMustMoveOut={selectionMustMoveOut}, highlightedCount={highlightedPawns.Count}");
    }

    // Store original local scales so we can scale pawns as a visible fallback when materials don't change
    private readonly Dictionary<GameObject, Vector3> originalScales = new Dictionary<GameObject, Vector3>();

    private void HighlightPawn(GameObject pawn)
    {
        if (pawn == null) return;

        // gather all renderers under pawn and change their colors/emission; save previous state per renderer
        var renderers = pawn.GetComponentsInChildren<Renderer>(true);
        var savedList = new List<RendererState>();

        if (renderers != null && renderers.Length > 0)
        {
            foreach (var renderer in renderers)
            {
                if (renderer == null) continue;
                var mat = renderer.material; // instance for this renderer
                if (mat == null) continue;

                RendererState state = new RendererState();
                state.renderer = renderer;

                if (mat.HasProperty("_Color"))
                {
                    state.hasColorProp = true;
                    state.color = mat.color;
                }
                else
                {
                    state.hasColorProp = false;
                    state.color = Color.white;
                }

                if (mat.HasProperty("_BaseColor"))
                {
                    state.hasBaseColorProp = true;
                    state.baseColor = mat.GetColor("_BaseColor");
                }
                else
                {
                    state.hasBaseColorProp = false;
                    state.baseColor = Color.white;
                }

                state.hadEmissionKeyword = mat.HasProperty("_EmissionColor") && mat.IsKeywordEnabled("_EMISSION");
                if (mat.HasProperty("_EmissionColor"))
                    state.emissionColor = mat.GetColor("_EmissionColor");
                else
                    state.emissionColor = Color.black;

                // Apply highlight color
                if (mat.HasProperty("_Color"))
                    mat.color = highlightColor;
                else if (mat.HasProperty("_BaseColor"))
                    mat.SetColor("_BaseColor", highlightColor);

                if (mat.HasProperty("_EmissionColor"))
                {
                    mat.EnableKeyword("_EMISSION");
                    mat.SetColor("_EmissionColor", highlightColor * 1.2f);
                }

                savedList.Add(state);
            }
        }

        // Fallback: scale pawn slightly to make it visually obvious even if material properties don't produce visible change
        if (!originalScales.ContainsKey(pawn))
        {
            originalScales[pawn] = pawn.transform.localScale;
            pawn.transform.localScale = pawn.transform.localScale * 1.5f;
        }

        if (savedList.Count > 0)
        {
            originalRendererStates[pawn] = savedList;
        }

        highlightedPawns.Add(pawn);
    }

    private void ClearHighlights()
    {
        foreach (var kv in originalRendererStates)
        {
            var pawn = kv.Key;
            var list = kv.Value;
            if (list == null) continue;
            foreach (var state in list)
            {
                if (state == null || state.renderer == null) continue;
                var renderer = state.renderer;
                var mat = renderer.material;
                if (mat == null) continue;

                if (state.hasColorProp)
                {
                    mat.color = state.color;
                }
                else if (state.hasBaseColorProp)
                {
                    mat.SetColor("_BaseColor", state.baseColor);
                }

                if (mat.HasProperty("_EmissionColor"))
                {
                    if (!state.hadEmissionKeyword)
                        mat.DisableKeyword("_EMISSION");
                    else
                    {
                        mat.EnableKeyword("_EMISSION");
                        mat.SetColor("_EmissionColor", state.emissionColor);
                    }
                }
            }
        }

        // Restore scales for any pawns we scaled
        foreach (var kv in originalScales)
        {
            var pawn = kv.Key;
            if (pawn == null) continue;
            pawn.transform.localScale = kv.Value;
        }

        highlightedPawns.Clear();
        originalRendererStates.Clear();
        originalScales.Clear();
    }

    private void ExecuteMove(int team, int pieceIndex, int diceRoll)
    {
        Debug.Log($"Executing move for team {team} piece {pieceIndex} by {diceRoll} steps.");
        int pos = teamPieceLocations[team][pieceIndex];

        int? dest = GetDestinationId(team, pos, diceRoll);
        if (!dest.HasValue)
        {
            Debug.LogWarning("Invalid or impossible move attempted; aborting.");
            ClearHighlights();
            awaitingSelection = false;
            return;
        }

        // Do not allow moving onto a location already occupied by same-team piece (should have been filtered earlier)
        if (IsOccupiedByOwnTeam(team, dest.Value))
        {
            Debug.LogWarning("Destination occupied by own piece; move not allowed.");
            ClearHighlights();
            awaitingSelection = false;
            return;
        }

        // Start per-step animation coroutine which will update logical positions incrementally and handle captures
        StartCoroutine(AnimateMoveSteps(team, pieceIndex, diceRoll, diceRoll));

        ClearHighlights();
        awaitingSelection = false;
        Debug.Log($"After ExecuteMove: awaitingSelection={awaitingSelection}, selectionDiceRoll={selectionDiceRoll}, selectionMustMoveOut={selectionMustMoveOut}");

        // Keep selection state cleared by checkValidPieces on the next roll; do not zero selectionDiceRoll/selectionMustMoveOut here.
    }

    // ComputeNextPosition helpers removed; using GetNextStepPosition below

    // We'll use this correct implementation
    private int? GetNextStepPosition(int team, int currentPosition)
    {
        if (currentPosition == -1)
            return getHomeStartForTeam(team);

        if (currentPosition <= -11)
        {
            int slot = -currentPosition - 11; // 0..3
            int nextSlot = slot + 1;
            if (nextSlot >= InternalHomeSlots) return null;
            // internal step encoding: internalStep=1 -> -11, internalStep=2 -> -12
            return -(10 + (nextSlot + 1));
        }

        if (currentPosition >= 0 && currentPosition < MapPointCount)
        {
            int home = getHomeForTeam(team);
            if (currentPosition == home) return -11;
            int next = (currentPosition - 1) % MapPointCount;
            if (next < 0) next += MapPointCount;
            return next;
        }

        return null;
    }

    private Vector3? GetWorldPositionForId(int team, int id)
    {
        const float pawnVerticalOffset = 0.5f;
        if (id >= 0 && id < MapPointCount)
        {
            var mp = mapPointArray[id];
            if (mp == null) return null;
            return mp.transform.position + Vector3.up * pawnVerticalOffset;
        }
        if (id <= -11)
        {
            int slot = -id - 11; // 0..3
            int globalIndex = team * InternalHomeSlots + slot;
            if (housePointsArray != null && globalIndex >= 0 && globalIndex < housePointsArray.Length)
            {
                var hp = housePointsArray[globalIndex];
                if (hp == null) return null;
                return hp.transform.position + Vector3.up * pawnVerticalOffset;
            }
            return null;
        }
        if (id >= MapPointCount)
        {
            int houseIndex = id - MapPointCount;
            if (housePointsArray != null && houseIndex >= 0 && houseIndex < housePointsArray.Length)
            {
                var hp = housePointsArray[houseIndex];
                if (hp == null) return null;
                return hp.transform.position + Vector3.up * pawnVerticalOffset;
            }
            return null;
        }
        return null;
    }

    private IEnumerator MovePawnArc(GameObject pawn, Vector3 from, Vector3 to, float duration, float arcHeight)
    {
        if (pawn == null) yield break;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            Vector3 basePos = Vector3.Lerp(from, to, t);
            // Parabolic arc: 4*t*(1-t) peaks at t=0.5 with value 1
            float arc = 4f * t * (1f - t) * arcHeight;
            pawn.transform.position = basePos + Vector3.up * arc;
            yield return null;
        }
        pawn.transform.position = to;
    }

    // AnimateMoveSteps now accepts the number of steps to animate (`steps`) and the original dice value (`originalDiceRoll`)
    // so we can preserve extra-turn behavior when forcing a single-step out for a roll of 6.
    private IEnumerator AnimateMoveSteps(int team, int pieceIndex, int steps, int originalDiceRoll)
    {
        GameObject pawn = GetPawnObject(team, pieceIndex);
        if (pawn == null) yield break;

        // mark global animation state so UI and turn logic waits
        isAnimatingMoves = true;

        if (!movingPawns.Add(pawn))
        {
            isAnimatingMoves = false;
            yield break;
        }

        int currentPos = teamPieceLocations[team][pieceIndex];

        // If the piece is in home (-1) and we're taking it out, only animate a single step to the start square
        if (currentPos == -1 && steps > 1)
        {
            steps = 1;
        }

        float stepDuration = 0.35f; // per-step animation duration
        float arcHeight = 0.6f;

        for (int step = 0; step < steps; step++)
        {
            int? next = GetNextStepPosition(team, currentPos);
            if (!next.HasValue)
            {
                Debug.LogWarning($"Cannot compute next step for team {team} from {currentPos}. Stopping.");
                break;
            }

            int nextPos = next.Value;

            var worldTarget = GetWorldPositionForId(team, nextPos);
            if (!worldTarget.HasValue)
            {
                Debug.LogWarning($"No world target for id {nextPos} (team {team}).");
                // still update logical position
                teamPieceLocations[team][pieceIndex] = nextPos;
                currentPos = nextPos;
                continue;
            }

            Vector3 startPos = pawn.transform.position;
            Vector3 targetPos = worldTarget.Value;

            // Play SFX for this single-step movement
            if (sfxPawnMove != null && sfxPawnMove.clip != null)
            {
                AudioSource.PlayClipAtPoint(sfxPawnMove.clip, startPos);
            }

            yield return StartCoroutine(MovePawnArc(pawn, startPos, targetPos, stepDuration, arcHeight));

            // Only capture opponents on the final step of the multi-step move (do not capture when passing over)
            if (step == steps - 1 && nextPos >= 0)
            {
                CaptureOpponentAt(nextPos);
            }

            // Update logical location after the step
            teamPieceLocations[team][pieceIndex] = nextPos;
            currentPos = nextPos;

            // small pause between steps
            yield return null;
        }

        // After per-step movement, check for slider start and perform a single-slide animation (one animation)
        int landedId = teamPieceLocations[team][pieceIndex];
        int teamSliderStart = GetSliderStartForTeam(team);
        if (landedId >= 0 && landedId == teamSliderStart)
        {
            int sliderStop = GetSliderStopForTeam(team);
            yield return StartCoroutine(PerformSliderMoveSingle(team, pieceIndex, sliderStop));
        }

        movingPawns.Remove(pawn);

        // Check for win after move
        CheckForWin();

        // After move: if the original dice used for this move was not 6 then end the turn; if it was 6, player/bot keeps the turn
        if (originalDiceRoll != 6)
            endTurn();

        isAnimatingMoves = false;
    }

    // Slider single animation: move pawn from current to final in one animation (no per-step arc)
    private IEnumerator PerformSliderMoveSingle(int team, int pieceIndex, int finalMapPointId)
    {
        GameObject pawn = GetPawnObject(team, pieceIndex);
        if (pawn == null) yield break;

        // If finalMapPointId is occupied by own team, skip slider move
        if (IsOccupiedByOwnTeam(team, finalMapPointId))
            yield break;

        // If an opponent occupies the slider stop, capture them
        CaptureOpponentAt(finalMapPointId);

        var worldTarget = GetWorldPositionForId(team, finalMapPointId);
        if (!worldTarget.HasValue)
            yield break;

        Vector3 startPos = pawn.transform.position;
        Vector3 targetPos = worldTarget.Value;

        // single-slide duration
        float duration = 0.45f;

        // Ensure the pawn is marked as moving for the duration of this animation.
        bool addedHere = false;
        if (!movingPawns.Contains(pawn))
        {
            movingPawns.Add(pawn);
            addedHere = true;
        }

        // play sfx once for the slide
        if (sfxPawnMove != null && sfxPawnMove.clip != null)
            AudioSource.PlayClipAtPoint(sfxPawnMove.clip, startPos);

        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            pawn.transform.position = Vector3.Lerp(startPos, targetPos, t);
            yield return null;
        }

        pawn.transform.position = targetPos;

        // update logical location
        teamPieceLocations[team][pieceIndex] = finalMapPointId;

        if (addedHere)
            movingPawns.Remove(pawn);

        // Check for win
        CheckForWin();

        yield break;
    }

    // Wrapper kept for older callers: wait until pawn finishes current movement then perform single-shot slider animation
    private IEnumerator PerformSliderMove(int team, int pieceIndex, int finalMapPointId)
    {
        GameObject pawn = GetPawnObject(team, pieceIndex);
        if (pawn == null) yield break;

        // Wait until the first animation is finished (pawn removed from movingPawns)
        while (movingPawns.Contains(pawn))
            yield return null;

        // small buffer frame to avoid visual hiccup
        yield return null;

        // Start the single-shot slider animation
        yield return StartCoroutine(PerformSliderMoveSingle(team, pieceIndex, finalMapPointId));
    }

    private GameObject GetPawnObject(int team, int pieceIndex)
    {
        switch (team)
        {
            case 0:
                if (pieceIndex >= 0 && pieceIndex < redPawns.Length) return redPawns[pieceIndex];
                break;
            case 1:
                if (pieceIndex >= 0 && pieceIndex < greenPawns.Length) return greenPawns[pieceIndex];
                break;
            case 2:
                if (pieceIndex >= 0 && pieceIndex < bluePawns.Length) return bluePawns[pieceIndex];
                break;
            case 3:
                if (pieceIndex >= 0 && pieceIndex < yellowPawns.Length) return yellowPawns[pieceIndex];
                break;
        }
        return null;
    }

    private int GetSliderStartForTeam(int team)
    {
        switch (team)
        {
            case 0: return redSliderStart;
            case 1: return greenSliderStart;
            case 2: return blueSliderStart;
            case 3: return yellowSliderStart;
            default: return 0;
        }
    }

    private int GetSliderStopForTeam(int team)
    {
        switch (team)
        {
            case 0: return redSliderStop;
            case 1: return greenSliderStop;
            case 2: return blueSliderStop;
            case 3: return yellowSliderStop;
            default: return 0;
        }
    }

    // --- Helpers for computing destinations, occupancy and captures ---

    // Returns destination id for a piece of `team` currently at `position` when moving `diceRoll` steps.
    // - returns null if move impossible (e.g. in-house, overshoot internal home)
    // - map point ids are >= 0
    // - internal house slots are returned as negative codes: -11..-14 (slot 0..3). The team is implicit from which team's array stores it.
    private int? GetDestinationId(int team, int position, int diceRoll)
    {
        // piece in waiting/home area can only move out on 6 -> goes to homeStart
        if (position == -1)
        {
            if (diceRoll == 6)
                return getHomeStartForTeam(team);
            return null;
        }

        // pieces already inside internal house (negative -11..-14) cannot move
        if (position <= -11)
            return null;

        // validate position is on board
        if (position < 0 || position >= MapPointCount)
            return null;

        // Count steps (backwards) from current position until we reach the team's home.
        // Movement travels backward over the circular board.
        int home = getHomeForTeam(team);
        if (home < 0) return null;

        int stepsToHomeStart = 0;
        int idx = position;
        while (idx != home && stepsToHomeStart <= MapPointCount)
        {
            idx = (idx - 1 + MapPointCount) % MapPointCount;
            stepsToHomeStart++;
        }

        if (stepsToHomeStart > MapPointCount)
            return null;

        if (diceRoll <= stepsToHomeStart)
        {
            int newPos = (position - diceRoll) % MapPointCount;
            if (newPos < 0) newPos += MapPointCount;
            return newPos;
        }
        else
        {
            int internalStep = diceRoll - stepsToHomeStart; // 1-based
            if (internalStep > InternalHomeSlots) return null;
            // encode internal step as negative id per-team: -11..-14
            int negativeId = -(10 + internalStep); // internalStep=1 -> -11
            return negativeId;
        }
    }

    // Returns true if the destination is occupied by a same-team piece
    private bool IsOccupiedByOwnTeam(int team, int destId)
    {
        for (int i = 0; i < 4; i++)
        {
            if (teamPieceLocations[team][i] == destId)
                return true;
        }
        return false;
    }

    // Find any opposing piece occupying destId and send it to waiting area (-1).
    // Only map-point collisions are meaningful across teams (destId >= 0). Internal house negative ids are per-team.
    private void CaptureOpponentAt(int destId)
    {
        if (destId < 0) return; // internal house codes are per-team; cannot capture there
        for (int t = 0; t < 4; t++)
        {
            for (int p = 0; p < 4; p++)
            {
                if (teamPieceLocations[t][p] == destId)
                {
                    Debug.Log($"Piece of team {t} at index {p} captured and sent to waiting area.");
                    teamPieceLocations[t][p] = -1; // waiting area

                    // Move pawn GameObject back to its initial saved world position if available
                    GameObject pawn = null;
                    switch (t)
                    {
                        case 0: if (p < redPawns.Length) pawn = redPawns[p]; break;
                        case 1: if (p < greenPawns.Length) pawn = greenPawns[p]; break;
                        case 2: if (p < bluePawns.Length) pawn = bluePawns[p]; break;
                        case 3: if (p < yellowPawns.Length) pawn = yellowPawns[p]; break;
                    }

                    if (pawn != null)
                    {
                        if (initialPawnPositions != null && initialPawnPositions.Length > t && initialPawnPositions[t] != null && initialPawnPositions[t].Length > p)
                        {
                            Vector3 savedPos = initialPawnPositions[t][p];
                            if (savedPos != Vector3.zero)
                            {
                                pawn.transform.position = savedPos;
                            }
                        }

                        // Ensure pawn not considered moving
                        movingPawns.Remove(pawn);
                    }
                }
            }
        }
    }

    // --- Movement validation helpers ---
    private bool canAnyPieceMove(int team, int diceRoll)
    {
        for (int i = 0; i < 4; i++)
        {
            int pos = teamPieceLocations[team][i];

            // piece already inside team house cannot move
            if (pos <= -11)
                continue;

            int? dest = GetDestinationId(team, pos, diceRoll);
            if (!dest.HasValue)
                continue;

            // destination blocked by own team? skip
            if (IsOccupiedByOwnTeam(team, dest.Value))
                continue;

            // destination valid and not blocked
            return true;
        }
        return false;
    }

    private bool canPieceMove(int team, int position, int diceRoll)
    {
        if (position < 0 || position >= MapPointCount)
            return false; // includes -1 and negative house codes: considered immovable here

        int home = getHomeForTeam(team);
        if (home < 0)
            return false;

        int stepsToHomeStart = 0;
        int idx = position;

        while (idx != home && stepsToHomeStart <= MapPointCount)
        {
            idx = (idx - 1 + MapPointCount) % MapPointCount;
            stepsToHomeStart++;
        }

        if (stepsToHomeStart > MapPointCount)
            return false;

        int totalAvailable = stepsToHomeStart + InternalHomeSlots;
        return diceRoll <= totalAvailable;
    }

    private int getHomeStartForTeam(int team)
    {
        switch (team)
        {
            case 0: return redHomeStart;
            case 1: return greenHomeStart;
            case 2: return blueHomeStart;
            case 3: return yellowHomeStart;
            default: return -1;
        }
    }

    private int getHomeForTeam(int team)
    {
        switch (team)
        {
            case 0: return redHome;
            case 1: return greenHome;
            case 2: return blueHome;
            case 3: return yellowHome;
            default: return -1;
        }
    }

    private void forceMove1stPieceOut()
    {
        Debug.Log("Forcing first piece out for team " + playerTeam);
        // animate a single-step out but preserve the extra-turn since this was triggered by a roll of 6
        StartCoroutine(AnimateMoveSteps(playerTeam, 0, 1, 6));
    }

    private void move(int steps)
    {
        Debug.Log("Moving " + steps + " steps for team " + playerTeam);
    }

    private void endTurn()
    {
        Debug.Log("Ending turn for team " + playerTeam);
        currentTurn = (currentTurn + 1) % 4;
        RotateDubbyToTeam(currentTurn);
        UpdateTurnIndicator(currentTurn);
        if (currentTurn != playerTeam)
        {
            botAction(currentTurn);
        }
    }

    private void RotateDubbyToTeam(int team)
    {
        if (dubby == null)
            return;

        float targetY = TeamAngleY(team);

        if (dubbyRotateCoroutine != null)
            StopCoroutine(dubbyRotateCoroutine);

        dubbyRotateCoroutine = StartCoroutine(RotateDubbyToAngle(targetY, 0.5f));
    }

    private void SetDubbyRotationImmediate(int team)
    {
        if (dubby == null) return;
        dubby.transform.rotation = Quaternion.Euler(0f, TeamAngleY(team), 0f);
    }

    private IEnumerator RotateDubbyToAngle(float targetY, float duration)
    {
        if (dubby == null) yield break;

        Quaternion start = dubby.transform.rotation;
        Quaternion target = Quaternion.Euler(0f, targetY, 0f);
        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            dubby.transform.rotation = Quaternion.Slerp(start, target, t);
            yield return null;
        }

        dubby.transform.rotation = target;
        dubbyRotateCoroutine = null;
    }

    private float TeamAngleY(int team)
    {
        switch (team)
        {
            case 2: return 45f;
            case 3: return 135f;
            case 0: return 225f;
            case 1: return 315f;
            default: return 0f;
        }
    }

    private void updatePieces()
    {
        Debug.Log("Updating pieces for all teams.");

        const float pawnVerticalOffset = 0.5f;
        const float positionEpsilonSqr = 0.0001f;

        for (int team = 0; team < 4; team++)
        {
            GameObject[] teamPawns = team switch
            {
                0 => redPawns,
                1 => greenPawns,
                2 => bluePawns,
                3 => yellowPawns,
                _ => null
            };

            if (teamPawns == null)
            {
                Debug.LogWarning($"Pawn array for team {team} is null.");
                continue;
            }

            for (int pieceIndex = 0; pieceIndex < 4; pieceIndex++)
            {
                if (pieceIndex >= teamPawns.Length)
                {
                    Debug.LogWarning($"Pawn array for team {team} has no element at index {pieceIndex}.");
                    continue;
                }

                GameObject pawn = teamPawns[pieceIndex];
                if (pawn == null)
                {
                    Debug.LogWarning($"Pawn object for team {team} at index {pieceIndex} is null.");
                    continue;
                }

                int id = teamPieceLocations[team][pieceIndex];
                if (id == -1)
                    continue;

                GameObject mapPoint = null;

                if (id >= 0 && id < MapPointCount)
                {
                    mapPoint = mapPointArray[id];
                    if (mapPoint == null)
                    {
                        Debug.LogWarning($"Map point at id {id} is not assigned (team {team}, piece {pieceIndex}).");
                        continue;
                    }
                }
                else if (id <= -11)
                {
                    int slot = -id - 11;
                    int globalIndex = team * InternalHomeSlots + slot;
                    if (housePointsArray != null && globalIndex >= 0 && globalIndex < housePointsArray.Length)
                    {
                        mapPoint = housePointsArray[globalIndex];
                        if (mapPoint == null)
                        {
                            Debug.LogWarning($"House point at global index {globalIndex} is not assigned (team {team}, slot {slot}).");
                            continue;
                        }
                    }
                    else
                    {
                        Debug.LogWarning($"Invalid house mapping for team {team} slot {slot} (global index {globalIndex}).");
                        continue;
                    }
                }
                else if (id >= MapPointCount)
                {
                    int houseIndex = id - MapPointCount;
                    if (housePointsArray != null && houseIndex >= 0 && houseIndex < housePointsArray.Length)
                    {
                        mapPoint = housePointsArray[houseIndex];
                        if (mapPoint == null)
                        {
                            Debug.LogWarning($"House point at index {houseIndex} is not assigned (team {team}, piece {pieceIndex}).");
                            continue;
                        }
                    }
                    else
                    {
                        Debug.LogWarning($"Invalid home index {id} for team {team} piece {pieceIndex}.");
                        continue;
                    }
                }
                else
                {
                    Debug.LogWarning($"Invalid map point id {id} for team {team} piece {pieceIndex}.");
                    continue;
                }

                Vector3 targetPosition = mapPoint.transform.position + Vector3.up * pawnVerticalOffset;

                if ((pawn.transform.position - targetPosition).sqrMagnitude <= positionEpsilonSqr)
                    continue;

                if (movingPawns.Contains(pawn))
                    continue;

                StartCoroutine(MovePawn(pawn, targetPosition, 0.5f));
            }
        }
    }

    private IEnumerator MovePawn(GameObject pawn, Vector3 targetPosition, float duration)
    {
        if (pawn == null)
            yield break;

        if (!movingPawns.Add(pawn))
            yield break;

        // Play pawn move SFX at pawn position (if provided). Use PlayClipAtPoint so multiple moves can overlap.
        if (sfxPawnMove != null && sfxPawnMove.clip != null)
        {
            AudioSource.PlayClipAtPoint(sfxPawnMove.clip, pawn.transform.position);
        }

        Vector3 startPosition = pawn.transform.position;
        float elapsed = 0f;

        if (duration <= 0f)
        {
            pawn.transform.position = targetPosition;
            movingPawns.Remove(pawn);
            yield break;
        }

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            pawn.transform.position = Vector3.Lerp(startPosition, targetPosition, t);
            yield return null;
        }

        pawn.transform.position = targetPosition;
        movingPawns.Remove(pawn);
    }

    private void botAction(int team)
    {
        if (team == playerTeam) return;
        if (gameEnded) return;

        StartCoroutine(BotTurnCoroutine(team));
    }

    private IEnumerator BotTurnCoroutine(int team)
    {
        Debug.Log("Bot for team " + team + " starting turn.");

        bool keepRolling = true;
        while (keepRolling)
        {
            yield return new WaitForSeconds(0.25f);

            int diceRoll = Random.Range(1, 7);
            Debug.Log($"Bot team {team} rolled {diceRoll}.");

            if (diceObject != null)
            {
                // play dice SFX for bot roll
                if (sfxDiceRoll != null && sfxDiceRoll.clip != null)
                {
                    Vector3 pos = Camera.main != null ? Camera.main.transform.position : Vector3.zero;
                    AudioSource.PlayClipAtPoint(sfxDiceRoll.clip, pos);
                }

                if (diceRotateCoroutine != null)
                    StopCoroutine(diceRotateCoroutine);
                diceRotateCoroutine = StartCoroutine(AnimateDiceVisual(diceRoll));

                while (diceRotateCoroutine != null)
                    yield return null;
            }
            else
            {
                yield return new WaitForSeconds(0.05f);
            }

            bool allAtHome = true;
            for (int i = 0; i < 4; i++)
            {
                if (teamPieceLocations[team][i] != -1)
                {
                    allAtHome = false;
                    break;
                }
            }

            if (diceRoll == 6 && allAtHome)
            {
                // Move one piece out (single-step) but preserve extra roll because original dice was 6
                yield return StartCoroutine(AnimateMoveSteps(team, 0, 1, 6));
                // After animation, since originalDiceRoll was 6, bot gets another roll; continue looping
                yield return new WaitForSeconds(0.15f);
                continue;
            }

            int chosenPiece = -1;
            int chosenDest = 0;
            int bestScore = int.MinValue;

            for (int pieceIndex = 0; pieceIndex < 4; pieceIndex++)
            {
                int pos = teamPieceLocations[team][pieceIndex];
                int? dest = GetDestinationId(team, pos, diceRoll);
                if (!dest.HasValue)
                    continue;
                if (IsOccupiedByOwnTeam(team, dest.Value))
                    continue;

                int score = 0;

                if (dest.Value >= 0)
                {
                    bool captures = false;
                    for (int t = 0; t < 4; t++)
                    {
                        if (t == team) continue;
                        for (int p = 0; p < 4; p++)
                        {
                            if (teamPieceLocations[t][p] == dest.Value)
                            {
                                captures = true;
                                break;
                            }
                        }
                        if (captures) break;
                    }
                    if (captures) score += 100;
                }

                if (dest.Value <= -11)
                    score += 50;

                if (pos == -1)
                    score += 10;

                if (dest.Value >= 0 && dest.Value == GetSliderStartForTeam(team))
                    score += 20;

                score += (3 - pieceIndex);

                if (score > bestScore)
                {
                    bestScore = score;
                    chosenPiece = pieceIndex;
                    chosenDest = dest.Value;
                }
            }

            if (chosenPiece == -1)
            {
                Debug.Log($"Bot team {team} has no valid moves for roll {diceRoll}. Ending turn.");
                endTurn();
                yield break;
            }

            Debug.Log($"Bot team {team} moves piece {chosenPiece} to {chosenDest}.");

            // Animate the move (AnimateMoveSteps will handle captures and logical updates)
            yield return StartCoroutine(AnimateMoveSteps(team, chosenPiece, diceRoll, diceRoll));

            // After animation, if diceRoll==6 bot gets another roll — loop will continue; otherwise animation already called endTurn
            if (diceRoll == 6)
            {
                Debug.Log($"Bot team {team} earned an extra roll for rolling a 6.");
                yield return new WaitForSeconds(0.15f);
                continue;
            }

            // If we reach here, AnimateMoveSteps already ended the bot's turn (originalDiceRoll != 6)
            keepRolling = false;
        }
    }

    private IEnumerator AnimateDiceVisual(int diceRoll)
    {
        if (diceObject == null)
        {
            yield break;
        }

        float spinDuration = 0.5f;
        float t = 0f;

        Vector3 startPos = diceObject.transform.localPosition;

        Vector3 initialAxis = Random.onUnitSphere;
        Vector3 finalAxis = Random.onUnitSphere;
        float initialSpeed = Random.Range(800f, 1200f);
        float minResidualSpeed = 60f;
        float jitter = 40f;
        float bobAmplitude = 0.18f;

        while (t < spinDuration)
        {
            t += Time.deltaTime;
            float normalized = Mathf.Clamp01(t / spinDuration);
            float ease = 1f - Mathf.SmoothStep(0f, 1f, normalized);
            float currentSpeed = Mathf.Max(minResidualSpeed, initialSpeed * ease);
            Vector3 currentAxis = Vector3.Slerp(initialAxis, finalAxis, normalized);
            diceObject.transform.Rotate(currentAxis, currentSpeed * Time.deltaTime, Space.Self);
            Quaternion jitterQ = Quaternion.Euler(Random.onUnitSphere * (jitter * ease) * Time.deltaTime);
            diceObject.transform.localRotation = diceObject.transform.localRotation * jitterQ;
            float bob = Mathf.Sin(normalized * Mathf.PI * 2f) * bobAmplitude * ease;
            diceObject.transform.localPosition = startPos + Vector3.up * bob;
            yield return null;
        }

        diceObject.transform.localPosition = startPos;

        Vector3 targetEuler = EulerForDiceValue(diceRoll);
        Quaternion start = diceObject.transform.localRotation;
        Quaternion target = Quaternion.Euler(targetEuler);
        float rotateToFaceDuration = 0.35f;
        float elapsed = 0f;
        while (elapsed < rotateToFaceDuration)
        {
            elapsed += Time.deltaTime;
            float tt = Mathf.Clamp01(elapsed / rotateToFaceDuration);
            diceObject.transform.localRotation = Quaternion.Slerp(start, target, tt);
            yield return null;
        }
        diceObject.transform.localRotation = target;

        yield return new WaitForSeconds(0.1f);

        diceRotateCoroutine = null;
    }

    private void OnDrawGizmos()
    {
        if (Application.isPlaying && mapPointArray != null)
        {
            // Draw all map points in scene view for debugging
            Gizmos.color = Color.red;
            foreach (var mp in mapPointArray)
            {
                if (mp != null)
                    Gizmos.DrawSphere(mp.transform.position, 0.2f);
            }

            // Draw all house points
            Gizmos.color = Color.blue;
            if (housePointsArray != null)
            {
                foreach (var hp in housePointsArray)
                {
                    if (hp != null)
                        Gizmos.DrawSphere(hp.transform.position, 0.2f);
                }
            }
        }
    }

    // Check if any team has all 4 pieces inside their internal home slots (-11..-14)
    private void CheckForWin()
    {
        if (gameEnded) return;

        for (int t = 0; t < 4; t++)
        {
            bool allInHouse = true;
            for (int p = 0; p < 4; p++)
            {
                int v = teamPieceLocations[t][p];
                if (!(v <= -11 && v >= -14))
                {
                    allInHouse = false;
                    break;
                }
            }
            if (allInHouse)
            {
                EndGame(t);
                return;
            }
        }
    }

    private void EndGame(int winningTeam)
    {
        gameEnded = true;
        Debug.Log($"Team {winningTeam} has won the game!");

        // Disable roll button
        if (rollDiceButton != null)
            rollDiceButton.SetActive(false);

        // Clear any selection
        ClearHighlights();
        awaitingSelection = false;

        // Show end game panel with result text
        if (endGamePanel != null)
        {
            endGamePanel.SetActive(true);
            var resultText = endGamePanel.GetComponentInChildren<TextMeshProUGUI>();
            if (resultText != null)
            {
                if (winningTeam == playerTeam)
                {
                    resultText.text = "You Win";
                    resultText.color = Color.green;
                }
                else
                {
                    resultText.text = "You Lose";
                    resultText.color = Color.red;
                }
            }
        }

        // Update turn indicator with winning message if available
        if (turnIndicatorPanel != null)
        {
            TextMeshProUGUI tmpText = turnIndicatorPanel.GetComponentInChildren<TextMeshProUGUI>();
            if (tmpText != null)
            {
                tmpText.text = $"Team {winningTeam} wins!";
                tmpText.color = Color.white;
            }
            else
            {
                var uiText = turnIndicatorPanel.GetComponentInChildren<UnityEngine.UI.Text>();
                if (uiText != null)
                {
                    uiText.text = $"Team {winningTeam} wins!";
                    uiText.color = Color.white;
                }
            }
        }
    }

    /*private void OnGUI()
    {
        // Display basic info on teams and pieces
        for (int t = 0; t < 4; t++)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"Team {t}: ", GUILayout.Width(80));
            for (int p = 0; p < 4; p++)
            {
                if (teamPieceLocations[t][p] >= 0)
                {
                    // Map point id
                    GUILayout.Label($"[{teamPieceLocations[t][p]}] ", GUILayout.Width(50));
                }
                else
                {
                    // Waiting area or home (off-board)
                    GUILayout.Label($"[-] ", GUILayout.Width(50));
                }
            }
            GUILayout.EndHorizontal();
        }

        GUILayout.BeginHorizontal();
        GUILayout.Label($"Current turn: Team {currentTurn}");
        GUILayout.EndHorizontal();
    }*/
}
