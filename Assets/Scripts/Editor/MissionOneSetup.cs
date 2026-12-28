#if UNITY_EDITOR
using System;
using System.Linq;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 一次性把“任务一”的完整 A→B→C 流程摆进 Mission 场景：
/// A 出生点、B 营地/右侧引导者/持续怪潮、C 两波怪/跳跃平台/最右蝙蝠洞/最左撤离区。
/// 菜单：Tools/任务一/搭建完整流程 (Mission 场景)。可以重复执行；它只重建自己生成的对象，
/// 不会动 A 区原来的波次、地形、大厅或其它手工摆放的内容。
/// </summary>
public static class MissionOneSetup
{
    private const string MissionScenePath = "Assets/Scenes/Mission.unity";
    private const string SlimePrefabPath = "Assets/Prefabs/Enemies/Slime.prefab";
    private const string BatPrefabPath = "Assets/Prefabs/Enemies/EnemyBat.prefab";
    private const string OneWayPlatformPrefabPath = "Assets/Prefabs/Environment/OneWayPlatform.prefab";
    private const string SignPrefabPath = "Assets/Prefabs/Environment/Sign.prefab";
    private const string BlackTilePath = "Assets/Art/Sprites/Environment/SolidBlackTile.png";
    private const int GroundMask = 1 << 3;

    // 只有这些名字是脚本生成的；重跑时先删掉旧版本，避免重复叠波次或重复根对象。
    private static readonly string[] GeneratedNames =
    {
        "A_PlayerSpawn",
        "B_PlayArea", "B_SpawnArea", "B_LoopDirector",
        "B_GuideNpcPlaceholder", "B_NpcUsePoint", "B_EndingTeleportPoint",
        "B_SpawnPoint_1", "B_SpawnPoint_2", "B_SpawnPoint_3",
        "C_Containment", "C_EscapeArea",
        "C_Wave1Trigger", "C_Wave1SpawnArea", "C_Wave1Director",
        "C_Wave1_SpawnPoint_1", "C_Wave1_SpawnPoint_2", "C_Wave1_SpawnPoint_3",
        "C_Wave2Trigger", "C_Wave2SpawnArea", "C_Wave2Director",
        "C_Wave2_SpawnPoint_1", "C_Wave2_SpawnPoint_2", "C_Wave2_SpawnPoint_3",
        "C_CaveSpawnArea", "C_CaveDirector", "C_CaveDarkBackdrop", "C_CaveUsePoint",
        "C_Cave_SpawnPoint_1", "C_Cave_SpawnPoint_2", "C_Cave_SpawnPoint_3",
        "C_Platform_1", "C_Platform_2", "C_Platform_3", "C_Platform_4",
        "MissionOneFlow",
    };

    [MenuItem("Tools/任务一/搭建完整流程 (Mission 场景)", false, 20)]
    public static void SetupMissionOne()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog("任务一", "请先停止 Play，再点这个菜单。\n搭建会保存场景，不能在运行时做。", "好");
            return;
        }

        try
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != MissionScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(MissionScenePath) == null)
                {
                    EditorUtility.DisplayDialog("任务一", $"找不到场景：{MissionScenePath}", "好");
                    return;
                }

                scene = EditorSceneManager.OpenScene(MissionScenePath, OpenSceneMode.Single);
            }

            Build(scene);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            EditorUtility.DisplayDialog("任务一搭建失败",
                "没有完成保存，请把 Console 里的红色报错发给我。\n\n" + exception.Message, "好");
        }
    }

    private static void Build(Scene scene)
    {
        Transform regionA = RequireTransform(scene, "Region_A");
        Transform regionB = RequireTransform(scene, "Region_B");
        Transform regionC = RequireTransform(scene, "Region_C");
        Transform spawnC = RequireTransform(scene, "Spawn_C");
        Transform exitATransform = RequireTransform(scene, "Exit_A");
        Transform exitBTransform = RequireTransform(scene, "Exit_B");
        AreaExit exitA = RequireAreaExit(exitATransform, "Exit_A");
        AreaExit exitB = RequireAreaExit(exitBTransform, "Exit_B");

        // 先清掉上一轮生成物。不会动 Region_A 里原来的 ArenaWaveDirector / A 区流程。
        foreach (string generatedName in GeneratedNames)
        {
            Transform stale = FindTransform(scene, generatedName);
            if (stale != null) UnityEngine.Object.DestroyImmediate(stale.gameObject);
        }

        NetworkWaveDirector aWaveDirector = UnityEngine.Object
            .FindObjectsByType<NetworkWaveDirector>(FindObjectsInactive.Include)
            .FirstOrDefault(director => director != null && director.transform.IsChildOf(regionA));
        if (aWaveDirector == null)
            throw new InvalidOperationException("Region_A 下找不到原有的 NetworkWaveDirector（A 区波次）。");

        MissionExtractGate extractGate = UnityEngine.Object
            .FindObjectsByType<MissionExtractGate>(FindObjectsInactive.Include)
            .FirstOrDefault();
        if (extractGate == null)
            throw new InvalidOperationException("Mission 场景里找不到 MissionExtractGate（失败判定仍由它负责）。");

        GameObject slimePrefab = RequireAsset<GameObject>(SlimePrefabPath);
        GameObject batPrefab = RequireAsset<GameObject>(BatPrefabPath);
        GameObject platformPrefab = RequireAsset<GameObject>(OneWayPlatformPrefabPath);
        GameObject signPrefab = RequireAsset<GameObject>(SignPrefabPath);
        Sprite blackTile = RequireAsset<Sprite>(BlackTilePath);
        Enemy slime = slimePrefab.GetComponent<Enemy>();
        Enemy bat = batPrefab.GetComponent<Enemy>();
        if (slime == null || bat == null)
            throw new InvalidOperationException("Slime / EnemyBat 预制体根上没有 Enemy 组件。");

        // 先探测原有地面，再摆平台/新区域。所有新坐标都相对各区的实际地面。
        Physics2D.SyncTransforms();
        float floorA = ProbeGround(-7.5f, -5.8f);
        float floorB = ProbeGround(580f, -6.2f);
        float floorC = ProbeGround(1100f, -7f);

        // ------------------------------------------------------------ A 区出生点
        Transform aPlayerSpawn = CreateAnchor("A_PlayerSpawn", regionA,
            new Vector3(-7.5f, floorA + 1.0f, 0f));

        // ------------------------------------------------------------ B 区营地
        float bTop = 8.5f;
        // 玩家判定用根节点位置；把它向地下多扩几格，避免贴地时 y 刚好卡在 Bounds 外。
        Vector2 bMin = new Vector2(531.5f, floorB - 2.0f);
        Vector2 bMax = new Vector2(622.25f, bTop);
        BoundsBox bPlayArea = CreateBoundsBox("B_PlayArea", regionB, bMin, bMax);
        BoundsBox bSpawnArea = CreateBoundsBox("B_SpawnArea", regionB,
            new Vector2(607.0f, floorB + 1.0f), new Vector2(621.8f, floorB + 5.5f));
        Transform[] bSpawnPoints =
        {
            CreateAnchor("B_SpawnPoint_1", regionB, new Vector3(611.5f, floorB + 2.0f, 0f)),
            CreateAnchor("B_SpawnPoint_2", regionB, new Vector3(614.5f, floorB + 2.0f, 0f)),
            CreateAnchor("B_SpawnPoint_3", regionB, new Vector3(617.5f, floorB + 2.0f, 0f)),
        };

        GameObject npc = (GameObject)PrefabUtility.InstantiatePrefab(signPrefab);
        npc.name = "B_GuideNpcPlaceholder";
        npc.transform.SetParent(regionB, false);
        npc.transform.position = new Vector3(612f, floorB + 0.7f, 0f);
        Sign sign = npc.GetComponent<Sign>();
        if (sign != null) sign.enabled = false;
        BoxCollider2D signCollider = npc.GetComponent<BoxCollider2D>();
        if (signCollider != null) signCollider.enabled = false;

        Transform bNpcPoint = CreateAnchor("B_NpcUsePoint", regionB,
            new Vector3(612f, floorB + 0.95f, 0f));
        Transform bEndingTeleportPoint = CreateAnchor("B_EndingTeleportPoint", regionB,
            new Vector3(612f, floorB + 1.0f, 0f));

        NetworkWaveDirector bLoopDirector = CreateDirector("B_LoopDirector", regionB,
            new Vector3(614f, floorB + 3f, 0f));
        ConfigureDirector(bLoopDirector, bSpawnArea, bPlayArea, bSpawnPoints,
            new[]
            {
                Wave("B 营地 · 第 1 批", slime, 2, bat, 1),
                Wave("B 营地 · 第 2 批", bat, 1, slime, 2),
                Wave("B 营地 · 第 3 批", bat, 2, slime, 1),
            },
            spawnInterval: 0.8f, startDelay: 0.5f, betweenWaveDelay: 1.5f, maxAlive: 8,
            loop: true, loopRefillDelay: 0.2f, aggroOnSpawn: true, relentlessBatSpeed: 0f);

        // ------------------------------------------------------------ C 区
        float cLeft = 1004.6f;
        float cRight = 1150.0f;
        float cTop = 8.5f;
        BoundsBox cContainment = CreateBoundsBox("C_Containment", regionC,
            new Vector2(cLeft, floorC + 0.05f), new Vector2(cRight, cTop));
        BoundsBox cEscapeArea = CreateBoundsBox("C_EscapeArea", regionC,
            new Vector2(984f, floorC - 2.0f), new Vector2(1014.5f, cTop));

        // C 出生点：从原来的最右端调到左侧洞外入口。Exit_B 仍然引用同一个 Spawn_C。
        Vector3 spawnCPosition = spawnC.position;
        spawnC.position = new Vector3(1015f, floorC + 1.05f, spawnCPosition.z);

        BoundsBox cWave1Trigger = CreateBoundsBox("C_Wave1Trigger", regionC,
            new Vector2(1028.5f, floorC - 2.0f), new Vector2(1041.5f, cTop));
        BoundsBox cWave1SpawnArea = CreateBoundsBox("C_Wave1SpawnArea", regionC,
            new Vector2(1034f, floorC + 1f), new Vector2(1052f, floorC + 5.5f));
        Transform[] cWave1SpawnPoints =
        {
            CreateAnchor("C_Wave1_SpawnPoint_1", regionC, new Vector3(1040f, floorC + 2f, 0f)),
            CreateAnchor("C_Wave1_SpawnPoint_2", regionC, new Vector3(1044f, floorC + 2f, 0f)),
            CreateAnchor("C_Wave1_SpawnPoint_3", regionC, new Vector3(1048f, floorC + 2f, 0f)),
        };
        NetworkWaveDirector cWave1Director = CreateDirector("C_Wave1Director", regionC,
            new Vector3(1044f, floorC + 3f, 0f));
        ConfigureDirector(cWave1Director, cWave1SpawnArea, cContainment, cWave1SpawnPoints,
            new[] { Wave("C 区 · 第一波", slime, 3, bat, 2) },
            spawnInterval: 0.55f, startDelay: 0.4f, betweenWaveDelay: 1.5f, maxAlive: 6,
            loop: false, loopRefillDelay: 0.2f, aggroOnSpawn: false, relentlessBatSpeed: 0f);

        // 中间平台区：4 块单向平台，从地面连续跳上去；最右侧第 4 块之后是第二波触发区。
        CreatePlatform("C_Platform_1", regionC, platformPrefab, 1060.5f, floorC + 2.4f, 4.5f);
        CreatePlatform("C_Platform_2", regionC, platformPrefab, 1066.8f, floorC + 4.0f, 4.4f);
        CreatePlatform("C_Platform_3", regionC, platformPrefab, 1073.6f, floorC + 3.2f, 5.0f);
        CreatePlatform("C_Platform_4", regionC, platformPrefab, 1080.0f, floorC + 5.0f, 5.2f);

        BoundsBox cWave2Trigger = CreateBoundsBox("C_Wave2Trigger", regionC,
            new Vector2(1088f, floorC - 2.0f), new Vector2(1098f, cTop));
        BoundsBox cWave2SpawnArea = CreateBoundsBox("C_Wave2SpawnArea", regionC,
            new Vector2(1099.5f, floorC + 1f), new Vector2(1117.5f, floorC + 5.5f));
        Transform[] cWave2SpawnPoints =
        {
            CreateAnchor("C_Wave2_SpawnPoint_1", regionC, new Vector3(1103f, floorC + 2f, 0f)),
            CreateAnchor("C_Wave2_SpawnPoint_2", regionC, new Vector3(1108f, floorC + 2f, 0f)),
            CreateAnchor("C_Wave2_SpawnPoint_3", regionC, new Vector3(1114f, floorC + 2f, 0f)),
        };
        NetworkWaveDirector cWave2Director = CreateDirector("C_Wave2Director", regionC,
            new Vector3(1108f, floorC + 3f, 0f));
        ConfigureDirector(cWave2Director, cWave2SpawnArea, cContainment, cWave2SpawnPoints,
            new[] { Wave("C 区 · 第二波", slime, 4, bat, 2) },
            spawnInterval: 0.55f, startDelay: 0.4f, betweenWaveDelay: 1.5f, maxAlive: 7,
            loop: false, loopRefillDelay: 0.2f, aggroOnSpawn: false, relentlessBatSpeed: 0f);

        // 最右侧蝙蝠洞：永远只刷蝙蝠、生成即锁定最近玩家、一直追击（速度 5.6，玩家初速 6）。
        BoundsBox cCaveSpawnArea = CreateBoundsBox("C_CaveSpawnArea", regionC,
            new Vector2(1133f, floorC + 1f), new Vector2(1143f, floorC + 5.5f));
        Transform[] cCaveSpawnPoints =
        {
            CreateAnchor("C_Cave_SpawnPoint_1", regionC, new Vector3(1135f, floorC + 2.5f, 0f)),
            CreateAnchor("C_Cave_SpawnPoint_2", regionC, new Vector3(1138f, floorC + 2.5f, 0f)),
            CreateAnchor("C_Cave_SpawnPoint_3", regionC, new Vector3(1141f, floorC + 2.5f, 0f)),
        };
        NetworkWaveDirector cCaveDirector = CreateDirector("C_CaveDirector", regionC,
            new Vector3(1138f, floorC + 3f, 0f));
        ConfigureDirector(cCaveDirector, cCaveSpawnArea, cContainment, cCaveSpawnPoints,
            new[] { Wave("C 区 · 洞穴蝙蝠（只出蝙蝠）", bat, 1) },
            spawnInterval: 0.7f, startDelay: 0.5f, betweenWaveDelay: 1.5f, maxAlive: 14,
            loop: true, loopRefillDelay: 0.15f, aggroOnSpawn: true, relentlessBatSpeed: 5.6f);

        GameObject caveBackdrop = new GameObject("C_CaveDarkBackdrop");
        caveBackdrop.transform.SetParent(regionC, false);
        caveBackdrop.transform.position = new Vector3(1140f, floorC + 2.8f, 0f);
        SpriteRenderer caveRenderer = caveBackdrop.AddComponent<SpriteRenderer>();
        caveRenderer.sprite = blackTile;
        caveRenderer.color = new Color(0.025f, 0.03f, 0.045f, 0.9f);
        caveRenderer.sortingLayerName = "BackGround";
        caveRenderer.sortingOrder = 20;
        caveBackdrop.transform.localScale = new Vector3(8f, 4.4f, 1f);

        Transform cCavePoint = CreateAnchor("C_CaveUsePoint", regionC,
            new Vector3(1138f, floorC + 0.95f, 0f));

        // ------------------------------------------------------------ 流程根对象
        GameObject flowObject = new GameObject("MissionOneFlow");
        flowObject.AddComponent<NetworkObject>();
        MissionOneFlow flow = flowObject.AddComponent<MissionOneFlow>();

        ReadCamera(exitA, new Vector2(530f, -11f), new Vector2(625f, 23f),
            out Vector2 bCameraMin, out Vector2 bCameraMax);
        ReadCamera(exitB, new Vector2(1004.73f, -8f), new Vector2(1150.27f, 11f),
            out Vector2 cCameraMin, out Vector2 cCameraMax);

        SerializedObject flowSerialized = new SerializedObject(flow);
        SetRef(flowSerialized, "aWaveDirector", aWaveDirector);
        SetRef(flowSerialized, "bLoopDirector", bLoopDirector);
        SetRef(flowSerialized, "cWave1Director", cWave1Director);
        SetRef(flowSerialized, "cWave2Director", cWave2Director);
        SetRef(flowSerialized, "cCaveDirector", cCaveDirector);
        SetRef(flowSerialized, "aPlayerSpawn", aPlayerSpawn);
        SetRef(flowSerialized, "bPlayArea", bPlayArea.Box);
        SetRef(flowSerialized, "cWave1Trigger", cWave1Trigger.Box);
        SetRef(flowSerialized, "cWave2Trigger", cWave2Trigger.Box);
        SetRef(flowSerialized, "cEscapeArea", cEscapeArea.Box);
        SetRef(flowSerialized, "cSpawnPoint", spawnC);
        SetRef(flowSerialized, "bNpcPoint", bNpcPoint);
        SetRef(flowSerialized, "cCavePoint", cCavePoint);
        SetRef(flowSerialized, "bEndingTeleportPoint", bEndingTeleportPoint);
        flowSerialized.FindProperty("bCameraMin").vector2Value = bCameraMin;
        flowSerialized.FindProperty("bCameraMax").vector2Value = bCameraMax;
        flowSerialized.FindProperty("cCameraMin").vector2Value = cCameraMin;
        flowSerialized.FindProperty("cCameraMax").vector2Value = cCameraMax;
        flowSerialized.FindProperty("bLightColor").colorValue = exitA.targetLightColor;
        flowSerialized.FindProperty("bLightIntensity").floatValue = exitA.targetLightIntensity;
        flowSerialized.FindProperty("cLightColor").colorValue = exitB.targetLightColor;
        flowSerialized.FindProperty("cLightIntensity").floatValue = exitB.targetLightIntensity;
        flowSerialized.FindProperty("showHud").boolValue = true;
        flowSerialized.FindProperty("showDebugStage").boolValue = false;
        flowSerialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(flow);

        // 旧 C 区右端撤离门禁用；全灭失败仍由 MissionExtractGate 处理。
        exitB.enabled = false;
        EditorUtility.SetDirty(exitB);
        extractGate.allowExtraction = false;
        EditorUtility.SetDirty(extractGate);

        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene))
            throw new InvalidOperationException("Mission 场景保存失败，请检查文件是否被其它程序占用。");
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        string message =
            "任务一流程已搭建并保存 Mission 场景。\n\n" +
            $"地面探测：A y={floorA:0.00}，B y={floorB:0.00}，C y={floorC:0.00}\n" +
            "A 出生点：Region_A/A_PlayerSpawn（x=-7.5）\n" +
            "B：B_LoopDirector（持续怪潮、生成即索敌）+ B_GuideNpcPlaceholder（右侧 NPC 占位）\n" +
            "C：两波怪 + 4 块跳跃平台 + C_CaveDirector（持续蝙蝠，5.6 追猎）\n" +
            "旧 C 右端撤离门已禁用，仍保留全灭失败。\n\n" +
            "现在可以直接 Play（建议你平时用的 Host 联机测试）。\n" +
            "想改 B/C 的出生范围或蝙蝠速度，在对应 _Director 和 BoundsBox 上调。";
        Debug.Log("[MissionOneSetup] 任务一搭建完成并已保存 Mission：" +
                  $"floorA={floorA:0.00}, floorB={floorB:0.00}, floorC={floorC:0.00}; " +
                  "A 出生点(-7.5)；B/C 波次、平台、NPC 占位、蝙蝠洞与旧门禁用均已写入。", flow);
        EditorUtility.DisplayDialog("任务一搭建完成", message, "好");
    }

    // ---------------------------------------------------------------- 对象创建

    private static BoundsBox CreateBoundsBox(string name, Transform parent, Vector2 min, Vector2 max)
    {
        GameObject gameObject = new GameObject(name);
        gameObject.transform.SetParent(parent, false);
        gameObject.transform.position = new Vector3((min.x + max.x) * 0.5f, (min.y + max.y) * 0.5f, 0f);
        BoxCollider2D collider = gameObject.AddComponent<BoxCollider2D>();
        collider.isTrigger = true;
        collider.size = max - min;
        BoundsBox bounds = gameObject.AddComponent<BoundsBox>();
        bounds.gizmoColor = new Color(1f, 0.55f, 0.15f, 0.2f);
        return bounds;
    }

    private static Transform CreateAnchor(string name, Transform parent, Vector3 worldPosition)
    {
        GameObject gameObject = new GameObject(name);
        gameObject.transform.SetParent(parent, false);
        gameObject.transform.position = worldPosition;
        return gameObject.transform;
    }

    private static NetworkWaveDirector CreateDirector(string name, Transform parent, Vector3 worldPosition)
    {
        GameObject gameObject = new GameObject(name);
        gameObject.transform.SetParent(parent, false);
        gameObject.transform.position = worldPosition;
        gameObject.AddComponent<NetworkObject>();
        return gameObject.AddComponent<NetworkWaveDirector>();
    }

    private static void CreatePlatform(string name, Transform parent, GameObject platformPrefab,
        float centerX, float topY, float width)
    {
        GameObject platform = (GameObject)PrefabUtility.InstantiatePrefab(platformPrefab);
        platform.name = name;
        platform.transform.SetParent(parent, false);
        // OneWayPlatform 预制体的碰撞盒高 0.3125、根在中心；y 减去一半高度，让平台顶面正好是 topY。
        platform.transform.position = new Vector3(centerX, topY - 0.15625f, 0f);
        platform.transform.localScale = new Vector3(width, 1f, 1f);
    }

    private static NetworkWaveDirector.WaveDefinition Wave(string label,
        Enemy first, int firstCount, Enemy second = null, int secondCount = 0)
    {
        if (second != null && secondCount > 0)
        {
            return new NetworkWaveDirector.WaveDefinition
            {
                label = label,
                groups = new[]
                {
                    new NetworkWaveDirector.EnemySpawnGroup { prefab = first, count = firstCount },
                    new NetworkWaveDirector.EnemySpawnGroup { prefab = second, count = secondCount },
                },
            };
        }

        return new NetworkWaveDirector.WaveDefinition
        {
            label = label,
            groups = new[]
            {
                new NetworkWaveDirector.EnemySpawnGroup { prefab = first, count = firstCount },
            },
        };
    }

    // ---------------------------------------------------------------- 配置写入

    private static void ConfigureDirector(NetworkWaveDirector director, BoundsBox spawnArea,
        BoundsBox containmentArea, Transform[] spawnPoints, NetworkWaveDirector.WaveDefinition[] waves,
        float spawnInterval, float startDelay, float betweenWaveDelay, int maxAlive,
        bool loop, float loopRefillDelay, bool aggroOnSpawn, float relentlessBatSpeed)
    {
        SerializedObject serialized = new SerializedObject(director);
        serialized.FindProperty("spawnPoints").arraySize = spawnPoints.Length;
        SerializedProperty spawnPointsProperty = serialized.FindProperty("spawnPoints");
        for (int i = 0; i < spawnPoints.Length; i++)
            spawnPointsProperty.GetArrayElementAtIndex(i).objectReferenceValue = spawnPoints[i];

        SerializedProperty wavesProperty = serialized.FindProperty("waves");
        wavesProperty.arraySize = waves.Length;
        for (int waveIndex = 0; waveIndex < waves.Length; waveIndex++)
        {
            NetworkWaveDirector.WaveDefinition wave = waves[waveIndex];
            SerializedProperty waveProperty = wavesProperty.GetArrayElementAtIndex(waveIndex);
            waveProperty.FindPropertyRelative("label").stringValue = wave.label;
            SerializedProperty groupsProperty = waveProperty.FindPropertyRelative("groups");
            groupsProperty.arraySize = wave.groups.Length;
            for (int groupIndex = 0; groupIndex < wave.groups.Length; groupIndex++)
            {
                NetworkWaveDirector.EnemySpawnGroup group = wave.groups[groupIndex];
                SerializedProperty groupProperty = groupsProperty.GetArrayElementAtIndex(groupIndex);
                groupProperty.FindPropertyRelative("prefab").objectReferenceValue = group.prefab;
                groupProperty.FindPropertyRelative("count").intValue = group.count;
            }
        }

        serialized.FindProperty("spawnArea").objectReferenceValue = spawnArea;
        serialized.FindProperty("spawnAreaPadding").floatValue = 0.35f;
        serialized.FindProperty("spawnGroundMask").intValue = GroundMask;
        serialized.FindProperty("spawnAreaAttempts").intValue = 32;
        serialized.FindProperty("spawnGroundOffset").floatValue = 0.05f;
        serialized.FindProperty("useAreaSpawn").boolValue = true;
        serialized.FindProperty("containmentArea").objectReferenceValue = containmentArea;
        serialized.FindProperty("constrainEnemiesToContainment").boolValue = true;
        serialized.FindProperty("startTrigger").objectReferenceValue = null;
        serialized.FindProperty("startAutomaticallyOnPlayerEnter").boolValue = false;
        serialized.FindProperty("spawnInterval").floatValue = spawnInterval;
        serialized.FindProperty("startDelay").floatValue = startDelay;
        serialized.FindProperty("betweenWaveDelay").floatValue = betweenWaveDelay;
        serialized.FindProperty("maxAliveEnemies").intValue = maxAlive;
        serialized.FindProperty("loopForever").boolValue = loop;
        serialized.FindProperty("loopRefillDelay").floatValue = loopRefillDelay;
        serialized.FindProperty("aggroOnSpawn").boolValue = aggroOnSpawn;
        serialized.FindProperty("relentlessBatChaseSpeed").floatValue = relentlessBatSpeed;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(director);
    }

    private static void SetRef(SerializedObject serialized, string propertyName, UnityEngine.Object value)
    {
        SerializedProperty property = serialized.FindProperty(propertyName);
        if (property == null)
            throw new InvalidOperationException($"MissionOneFlow 缺少序列化字段 {propertyName}。");
        property.objectReferenceValue = value;
    }

    private static void ReadCamera(AreaExit exit, Vector2 fallbackMin, Vector2 fallbackMax,
        out Vector2 min, out Vector2 max)
    {
        if (exit != null && exit.targetCameraBounds != null)
        {
            Bounds bounds = exit.targetCameraBounds.WorldBounds;
            min = new Vector2(bounds.min.x, bounds.min.y);
            max = new Vector2(bounds.max.x, bounds.max.y);
            return;
        }

        min = exit != null ? exit.targetMinBounds : fallbackMin;
        max = exit != null ? exit.targetMaxBounds : fallbackMax;
    }

    // ---------------------------------------------------------------- 场景查找

    private static Transform RequireTransform(Scene scene, string name)
    {
        Transform transform = FindTransform(scene, name);
        if (transform == null)
            throw new InvalidOperationException($"Mission 场景找不到对象「{name}」。");
        return transform;
    }

    private static AreaExit RequireAreaExit(Transform transform, string label)
    {
        AreaExit exit = transform.GetComponent<AreaExit>();
        if (exit == null) exit = transform.GetComponentInChildren<AreaExit>(true);
        if (exit == null)
            throw new InvalidOperationException($"{label} 上没有 AreaExit 组件。");
        return exit;
    }

    private static Transform FindTransform(Scene scene, string name)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Transform transform in root.GetComponentsInChildren<Transform>(true))
            {
                if (transform.name == name) return transform;
            }
        }

        return null;
    }

    private static T RequireAsset<T>(string path) where T : UnityEngine.Object
    {
        T asset = AssetDatabase.LoadAssetAtPath<T>(path);
        if (asset == null)
            throw new InvalidOperationException($"找不到资源：{path}");
        return asset;
    }

    /// <summary>从上往下找指定 x 处最高的实体地面；找不到就回落到已知的地面高度。</summary>
    private static float ProbeGround(float x, float fallback)
    {
        RaycastHit2D[] hits = Physics2D.RaycastAll(new Vector2(x, 8f), Vector2.down, 30f, GroundMask);
        float best = float.NegativeInfinity;
        foreach (RaycastHit2D hit in hits)
        {
            if (hit.collider == null || hit.collider.isTrigger) continue;
            if (hit.point.y > best) best = hit.point.y;
        }

        if (!float.IsNegativeInfinity(best)) return best;
        Debug.LogWarning($"[MissionOneSetup] 在 x={x:0.##} 的地面探测没有命中，临时使用 fallback y={fallback:0.##}。" +
                         "如果平台/洞穴高度明显不对，请把这个警告发给我。");
        return fallback;
    }
}
#endif
