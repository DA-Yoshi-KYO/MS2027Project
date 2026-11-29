using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Cinemachine;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.Timeline;

/*
 * オープニングムービー(PF_OpeningMovie + TL_Opening)を作り直すエディタのツール
 * Tools/Player/オープニングムービーを作り直す
 *
 * 制作者：　秋野翔太
 */

// ========================================
/*
 * メモ
 * ・何度でも作り直せる(Timeline・プレハブ・マテリアルは同じ場所に上書きする。GUIDは変わらないので参照は切れない)
 *   ショットの時間・位置を変えたい時は、下の表(キーの時刻と位置)を直して作り直す。手でTimelineを直しても、作り直すと消える
 * ・撮影セット: 街から離れた_setPosition(街は原点のまわり約700m四方)に、Road・Floor・Bill・信号機の見た目で通りを1本作る
 * ・登場するもの(見た目だけ。ゲームのスクリプトは外す)
 *   ギロ: Player.prefabのModel(人型)。待機・走りはゲームと同じAnm_Giro_Idle / Anm_Giro_Run、跳ぶ・奇襲は仮のMunnkiのモーション。悪人3人: Villain_Soloのモデル。警察: Policeのモデル(視界のスポットライト付き)。レーザー: 赤い細い棒
 * ・足の高さ: モデルごとに待機のモーションを当てた時のつま先の高さを測り、足の裏が地面(Moverの高さ)にくるように置く(浮いて見えないように)
 * ・動き
 *   位置・向き: Rig(Animator)の1本のクリップで、ギロ・悪人・警察・カメラの子(Mover)の位置と向きを動かす(下の表のキー)
 *   モーション: キャラクターごとのAnimationトラックで、人型のクリップ(JumpLand・Run・Ambushなど)を並べる
 *   カメラ: Cinemachineトラックでショットを切り替える(全部カット)。各カメラはHardLookAtで見る相手を向く
 * ・時刻は秒。全体で_totalTime秒
 */
// ========================================

public static class CSED_OpeningMovieBuilder
{
    private const string _prefabPath = "Assets/Programmer/Prefab/Cinematic/PF_OpeningMovie.prefab";
    private const string _timelinePath = "Assets/Programmer/Timeline/TL_Opening.playable";
    private const string _laserMaterialPath = "Assets/Programmer/Material/Player/MT_OpeningLaser.mat";
    private const string _playerPrefabPath = "Assets/Programmer/Prefab/Entity/Player/Player.prefab";
    private const string _villainPrefabPath = "Assets/Programmer/Prefab/Entity/Villain/Villain_Solo.prefab";
    private const string _policePrefabPath = "Assets/Programmer/Prefab/Entity/Police/Police.prefab";
    private const string _buildingFolder = "Assets/Programmer/Prefab/Field/FieldElement/Building/";
    private const string _trafficLightPath = "Assets/Programmer/Prefab/Field/FieldElement/TrafficLight/TrafficLight.prefab";
    private const string _playerMotionFolder = "Assets/Programmer/PlaceholderAsset/Player/Munnki/Animation 1/";
    private const string _villainMotionFolder = "Assets/Designer/Motion/Villan/";
    private const string _giroIdlePath = "Assets/Designer/Motion/Anm_Giro_Idle.fbx";   // ギロの待機・走り(ゲームのAnimatorと同じもの)
    private const string _giroRunPath = "Assets/Designer/Motion/Anm_Giro_Run.fbx";

    private static readonly Vector3 _setPosition = new Vector3(0f, 0f, 2500f);   // 撮影セットの場所(街から離す)
    private const float _totalTime = 19f;

    // 登場するものの位置(撮影セットの中の位置)
    private static readonly Vector3 _lightTop = new Vector3(8.5f, 8f, 0f);        // 信号機の頭の上(着地する所)
    private static readonly Vector3 _villain1 = new Vector3(-1.5f, 0f, 44f);
    private static readonly Vector3 _villain2 = new Vector3(0.8f, 0f, 45.8f);
    private static readonly Vector3 _villain3 = new Vector3(1.6f, 0f, 43.2f);
    private const float _laserZ = 21f;

    // ギロの腰・頭の高さ(足の裏から。待機のモーションの骨から測る。カメラが見る所に使う)
    private static float s_giroHipsHeight = 0.9f;
    private static float s_giroHeadHeight = 1.4f;

    [MenuItem("Tools/Player/オープニングムービーを作り直す")]
    private static void Build()
    {
        EnsureFolder("Assets/Programmer/Prefab/Cinematic");
        EnsureFolder("Assets/Programmer/Timeline");

        TimelineAsset timeline = LoadOrCreateTimeline();
        Material laserMaterial = LoadOrCreateLaserMaterial();

        GameObject root = new GameObject("PF_OpeningMovie");
        try
        {
            root.transform.position = _setPosition;
            PlayableDirector director = root.AddComponent<PlayableDirector>();
            director.playableAsset = timeline;
            director.playOnAwake = false;
            root.AddComponent<CS_OpeningMovie>();

            BuildSet(root.transform, laserMaterial);

            // 動かすものは全部Rigの子(1本のクリップで位置・向きを動かす)
            Transform rig = CreateChild(root.transform, "Rig");
            Animator rigAnimator = rig.gameObject.AddComponent<Animator>();
            rigAnimator.updateMode = AnimatorUpdateMode.UnscaledTime;
            rigAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            AnimationClip giroIdle = LoadFirstClip(_giroIdlePath);
            AnimationClip villainIdle = LoadFirstClip(_villainMotionFolder + "Anm_Villan_Idle.fbx");
            Transform giro = CreateActor(rig, "Giro", _playerPrefabPath, giroIdle, out Animator giroAnimator);
            Transform villainA = CreateActor(rig, "Villain1", _villainPrefabPath, villainIdle, out Animator villainAnimatorA);
            Transform villainB = CreateActor(rig, "Villain2", _villainPrefabPath, villainIdle, out Animator villainAnimatorB);
            Transform villainC = CreateActor(rig, "Villain3", _villainPrefabPath, villainIdle, out Animator villainAnimatorC);
            Transform police = CreateActor(rig, "Police", _policePrefabPath, villainIdle, out Animator policeAnimator);
            AddPoliceVision(police);

            s_giroHipsHeight = MeasureBoneHeight(giro, giroAnimator, giroIdle, HumanBodyBones.Hips, s_giroHipsHeight);
            s_giroHeadHeight = MeasureBoneHeight(giro, giroAnimator, giroIdle, HumanBodyBones.Head, s_giroHeadHeight) + 0.08f;   // 骨は首の付け根寄りなので、少し上(顔の中心)
            Transform giroFeet = CreateChild(giro, "FeetTarget", new Vector3(0f, 0.25f, 0f));
            Transform giroHips = CreateChild(giro, "HipsTarget", new Vector3(0f, s_giroHipsHeight, 0f));
            Transform giroHead = CreateChild(giro, "HeadTarget", new Vector3(0f, s_giroHeadHeight, 0f));
            Transform groupCenter = CreateChild(rig, "VillainGroupTarget", (_villain1 + _villain2 + _villain3) / 3f + Vector3.up * 1.1f);

            var cameras = new List<(Transform cam, float start, float end)>
            {
                (CreateCamera(rig, "Cam1_Villains", groupCenter, 38f), 0f, 3.5f),
                (CreateCamera(rig, "Cam2_Feet", giroFeet, 28f), 3.5f, 6f),
                (CreateCamera(rig, "Cam3_JumpUp", giroHips, 50f), 6f, 7.9f),
                (CreateCamera(rig, "Cam4_Laser", giroHips, 40f), 7.9f, 9.9f),
                (CreateCamera(rig, "Cam5_Police", giroHips, 42f), 9.9f, 11.6f),
                (CreateCamera(rig, "Cam6_Ambush", groupCenter, 40f), 11.6f, 13.1f),
                (CreateCamera(rig, "Cam7_Ambush2", giroHips, 40f), 13.1f, 15f),
                (CreateCamera(rig, "Cam8_Face", giroHead, 35f), 15f, _totalTime),
            };

            ClearTimeline(timeline);
            AnimationClip motion = BuildMotionClip(rig, giro, villainA, villainB, villainC, police, cameras.Select(c => c.cam).ToList());
            AddSubAsset(timeline, motion);

            AnimationTrack rigTrack = timeline.CreateTrack<AnimationTrack>(null, "Positions");
            AddClip(rigTrack, motion, 0f, _totalTime, 0f);
            director.SetGenericBinding(rigTrack, rigAnimator);

            ActivationTrack giroActivation = timeline.CreateTrack<ActivationTrack>(null, "Giro Appears");
            giroActivation.postPlaybackState = ActivationTrack.PostPlaybackState.Active;
            TimelineClip appear = giroActivation.CreateDefaultClip();
            appear.start = 3.5;
            appear.duration = _totalTime - 3.5f;
            director.SetGenericBinding(giroActivation, giro.gameObject);

            BuildGiroMotions(timeline, director, giroAnimator);
            BuildVillainMotions(timeline, director, villainAnimatorA, 0f, 12.0f, 0f);
            BuildVillainMotions(timeline, director, villainAnimatorB, 0.4f, 13.2f, 0.4f);
            BuildVillainMotions(timeline, director, villainAnimatorC, 0.8f, 14.3f, 0.8f);
            BuildPoliceMotions(timeline, director, policeAnimator);
            BuildCameraTrack(timeline, director, cameras);

            timeline.durationMode = TimelineAsset.DurationMode.FixedLength;
            timeline.fixedDuration = _totalTime;
            EditorUtility.SetDirty(timeline);
            AssetDatabase.SaveAssets();

            PrefabUtility.SaveAsPrefabAsset(root, _prefabPath);
            Debug.Log($"[CSED_OpeningMovieBuilder] オープニングムービーを作り直しました: {_prefabPath}");
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    // ========================================
    // 撮影セット
    // ========================================

    private static void BuildSet(Transform root, Material laserMaterial)
    {
        Transform set = CreateChild(root, "Set");

        // 道路と歩道
        PlaceFitted(set, _buildingFolder + "Road.prefab", "Road", new Vector3(0f, -0.1f, 20f), new Vector3(14f, 0.2f, 110f));
        PlaceFitted(set, _buildingFolder + "Floor.prefab", "SidewalkL", new Vector3(-10f, 0.05f, 20f), new Vector3(6f, 0.3f, 110f));
        PlaceFitted(set, _buildingFolder + "Floor.prefab", "SidewalkR", new Vector3(10f, 0.05f, 20f), new Vector3(6f, 0.3f, 110f));

        // 通りの両側のビル(高さを変えて並べる)
        float[] heights = { 18f, 30f, 14f, 24f, 34f, 20f, 26f, 16f };
        for (int i = 0; i < heights.Length; i++)
        {
            float z = -24f + i * 13f;
            float h = heights[i];
            float h2 = heights[(i + 3) % heights.Length];
            PlaceFitted(set, _buildingFolder + "Bill.prefab", $"BillL{i}", new Vector3(-19f, h * 0.5f, z), new Vector3(11f, h, 11f));
            PlaceFitted(set, _buildingFolder + "Bill.prefab", $"BillR{i}", new Vector3(19f, h2 * 0.5f, z + 5f), new Vector3(11f, h2, 11f));
        }

        // 信号機(見た目だけ。SAの判定などのスクリプト・当たり判定は外す)
        GameObject trafficLight = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(_trafficLightPath));
        PrefabUtility.UnpackPrefabInstance(trafficLight, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        trafficLight.transform.SetParent(set, false);
        trafficLight.transform.localPosition = new Vector3(_lightTop.x, 0f, _lightTop.z);
        StripToVisual(trafficLight);

        // レーザー(通りを横切る赤い棒を2本)
        CreateLaser(set, laserMaterial, 0.9f);
        CreateLaser(set, laserMaterial, 1.7f);
    }

    private static void CreateLaser(Transform parent, Material material, float height)
    {
        GameObject laser = GameObject.CreatePrimitive(PrimitiveType.Cube);
        laser.name = $"Laser_{height:F1}";
        Object.DestroyImmediate(laser.GetComponent<Collider>());
        laser.transform.SetParent(parent, false);
        laser.transform.localPosition = new Vector3(0f, height, _laserZ);
        laser.transform.localScale = new Vector3(14f, 0.04f, 0.04f);
        laser.GetComponent<MeshRenderer>().sharedMaterial = material;
    }

    // プレハブを置き、見た目の大きさがsizeの箱にぴったり収まるように拡大縮小する
    private static void PlaceFitted(Transform parent, string prefabPath, string name, Vector3 center, Vector3 size)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        instance.name = name;
        instance.transform.SetParent(null, false);
        instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        instance.transform.localScale = Vector3.one;

        Bounds bounds = GetBounds(instance);
        Vector3 scale = new Vector3(
            size.x / Mathf.Max(0.001f, bounds.size.x),
            size.y / Mathf.Max(0.001f, bounds.size.y),
            size.z / Mathf.Max(0.001f, bounds.size.z));
        instance.transform.localScale = scale;
        Vector3 scaledCenter = Vector3.Scale(bounds.center, scale);

        instance.transform.SetParent(parent, false);
        instance.transform.localPosition = center - scaledCenter;
        StripToVisual(instance);
    }

    // ========================================
    // 登場するもの
    // ========================================

    // プレハブの中のモデル(Animatorの付いた子)だけを取り出して、Moverの子にする
    // 足の裏がMoverの高さ(地面)にくるように、待機のモーション(idle)を当てた時の足の高さでモデルの高さを合わせる
    private static Transform CreateActor(Transform rig, string name, string prefabPath, AnimationClip idle, out Animator animator)
    {
        Transform mover = CreateChild(rig, name);

        GameObject contents = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            Animator source = contents.GetComponentsInChildren<Animator>(true).FirstOrDefault(a => a.avatar != null && a.avatar.isHuman)
                ?? contents.GetComponentInChildren<Animator>(true);
            Vector3 localOffset = contents.transform.InverseTransformPoint(source.transform.position);
            Quaternion localRotation = Quaternion.Inverse(contents.transform.rotation) * source.transform.rotation;
            Vector3 lossyScale = source.transform.lossyScale;

            GameObject model = Object.Instantiate(source.gameObject);
            model.name = "Model";
            model.transform.SetParent(mover, false);
            model.transform.localPosition = localOffset;
            model.transform.localRotation = localRotation;
            model.transform.localScale = lossyScale;
            model.SetActive(true);
            StripToVisual(model);

            animator = model.GetComponent<Animator>();
            animator.runtimeAnimatorController = null;
            animator.applyRootMotion = false;
            animator.updateMode = AnimatorUpdateMode.UnscaledTime;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            float soleHeight = GetSoleHeight(animator, idle);
            model.transform.position -= Vector3.up * (soleHeight - mover.position.y);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
        return mover;
    }

    // 待機のモーションを当てた時の、足の裏の高さ(ワールド)。つま先の骨(無ければ足首の骨)から求める
    // 待機のモーションを当てた時の骨の高さ(moverから)。測れなければfallback
    private static float MeasureBoneHeight(Transform mover, Animator animator, AnimationClip idle, HumanBodyBones bone, float fallback)
    {
        Transform boneTransform = animator.isHuman ? animator.GetBoneTransform(bone) : null;
        if (boneTransform == null || idle == null) return fallback;

        AnimationMode.StartAnimationMode();
        try
        {
            AnimationMode.SampleAnimationClip(animator.gameObject, idle, 0f);
            return boneTransform.position.y - mover.position.y;
        }
        finally
        {
            AnimationMode.StopAnimationMode();
        }
    }

    private static float GetSoleHeight(Animator animator, AnimationClip idle)
    {
        const float toeToSole = 0.03f;     // つま先の骨から足の裏まで(m)
        const float ankleToSole = 0.08f;   // 足首の骨から足の裏まで(m)
        bool sampled = idle != null;
        if (sampled)
        {
            AnimationMode.StartAnimationMode();
            AnimationMode.SampleAnimationClip(animator.gameObject, idle, 0f);
        }
        try
        {
            float lowest = float.MaxValue;
            foreach ((HumanBodyBones toe, HumanBodyBones foot) in new[] { (HumanBodyBones.LeftToes, HumanBodyBones.LeftFoot), (HumanBodyBones.RightToes, HumanBodyBones.RightFoot) })
            {
                Transform toeBone = animator.isHuman ? animator.GetBoneTransform(toe) : null;
                Transform footBone = animator.isHuman ? animator.GetBoneTransform(foot) : null;
                if (toeBone != null) lowest = Mathf.Min(lowest, toeBone.position.y - toeToSole);
                else if (footBone != null) lowest = Mathf.Min(lowest, footBone.position.y - ankleToSole);
            }
            if (lowest < float.MaxValue) return lowest;

            // 人型でない時は、見た目の一番下
            return GetBounds(animator.gameObject).min.y;
        }
        finally
        {
            if (sampled) AnimationMode.StopAnimationMode();
        }
    }

    // 警察の視界(前を照らすスポットライト)
    private static void AddPoliceVision(Transform police)
    {
        Transform vision = CreateChild(police, "Vision", new Vector3(0f, 1.7f, 0.2f));
        vision.localRotation = Quaternion.Euler(25f, 0f, 0f);
        Light light = vision.gameObject.AddComponent<Light>();
        light.type = LightType.Spot;
        light.spotAngle = 55f;
        light.range = 18f;
        light.color = new Color(1f, 0.85f, 0.4f);
        light.intensity = 2500f;
        if (vision.GetComponent<HDAdditionalLightData>() == null) vision.gameObject.AddComponent<HDAdditionalLightData>();
    }

    private static Transform CreateCamera(Transform rig, string name, Transform lookAt, float fieldOfView)
    {
        Transform cameraTransform = CreateChild(rig, name);
        CinemachineCamera cinemachineCamera = cameraTransform.gameObject.AddComponent<CinemachineCamera>();
        cinemachineCamera.LookAt = lookAt;
        cinemachineCamera.Priority = -100;   // Timelineで使う時以外は選ばれないように
        LensSettings lens = cinemachineCamera.Lens;
        lens.FieldOfView = fieldOfView;
        lens.NearClipPlane = 0.05f;
        lens.FarClipPlane = 600f;
        cinemachineCamera.Lens = lens;
        cameraTransform.gameObject.AddComponent<CinemachineHardLookAt>();
        return cameraTransform;
    }

    // スクリプト・当たり判定・ネットワークの部品を外して、見た目だけにする
    private static void StripToVisual(GameObject target)
    {
        foreach (Collider collider in target.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(collider);
        foreach (Rigidbody body in target.GetComponentsInChildren<Rigidbody>(true)) Object.DestroyImmediate(body);
        // 依存のある部品があるので、外せるまで何度か回す
        for (int pass = 0; pass < 4; pass++)
        {
            foreach (MonoBehaviour behaviour in target.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null) continue;
                Object.DestroyImmediate(behaviour);
            }
        }
    }

    // ========================================
    // 位置・向きのクリップ
    // ========================================

    private struct Key
    {
        public float time;
        public Vector3 position;
        public float yaw;
        public Key(float time, Vector3 position, float yaw) { this.time = time; this.position = position; this.yaw = yaw; }
    }

    private static AnimationClip BuildMotionClip(Transform rig, Transform giro, Transform villainA, Transform villainB, Transform villainC,
        Transform police, List<Transform> cameras)
    {
        AnimationClip clip = new AnimationClip { name = "Opening_Positions", frameRate = 60f };

        // ギロ: 信号機へ落ちて着地 → 上へ跳んで通りへ → 走ってレーザーを跳び越える → 警察の後ろを抜ける → 3人を奇襲 → 立ち止まる
        Vector3 nearV1 = _villain1 + new Vector3(-0.6f, 0f, -1.1f);
        Vector3 nearV2 = _villain2 + new Vector3(0.1f, 0f, 1.2f);
        Vector3 nearV3 = _villain3 + new Vector3(1.0f, 0f, -0.8f);
        AddKeys(clip, rig, giro, new[]
        {
            new Key(0f, _lightTop + Vector3.up * 6f, 200f),
            new Key(3.5f, _lightTop + Vector3.up * 6f, 200f),
            new Key(4.1f, _lightTop, 200f),
            new Key(6.2f, _lightTop, 200f),
            new Key(6.9f, new Vector3(6f, 12f, 6f), 320f),
            new Key(7.6f, new Vector3(2f, 0f, 14f), 345f),
            new Key(9.0f, new Vector3(1f, 0f, 19f), 0f),
            new Key(9.3f, new Vector3(0.8f, 2.4f, _laserZ), 0f),
            new Key(9.6f, new Vector3(0.6f, 0f, 23.5f), 0f),
            new Key(11.2f, new Vector3(-3f, 0f, 36f), 345f),
            new Key(11.6f, nearV1, 30f),
            new Key(12.7f, nearV1, 30f),
            new Key(12.9f, nearV2, 160f),
            new Key(13.8f, nearV2, 160f),
            new Key(14.0f, nearV3, 300f),
            new Key(15.0f, nearV3, 300f),
            new Key(15.6f, nearV3, 180f),
            new Key(_totalTime, nearV3, 180f),
        });

        // 悪人: たむろ → 奇襲されて吹き飛ぶ(奇襲した方と反対へ)
        AddKeys(clip, rig, villainA, KnockKeys(_villain1, 120f, 12.0f, new Vector3(1.5f, 0f, 3.5f)));
        AddKeys(clip, rig, villainB, KnockKeys(_villain2, 200f, 13.2f, new Vector3(0f, 0f, -3.5f)));
        AddKeys(clip, rig, villainC, KnockKeys(_villain3, 280f, 14.3f, new Vector3(-3.2f, 0f, 1.2f)));

        // 警察: 通りを横切るように見回る(ギロとは反対を向いている)
        AddKeys(clip, rig, police, new[]
        {
            new Key(0f, new Vector3(0.5f, 0f, 29f), 90f),
            new Key(_totalTime, new Vector3(2.5f, 0f, 29f), 90f),
        });

        // カメラ(cameras[0]〜[7]。ショットの始めと終わりの位置。向きはHardLookAtが決める)
        AddKeys(clip, rig, cameras[0], new[] { new Key(0f, new Vector3(-7f, 0.9f, 35.5f), 0f), new Key(3.5f, new Vector3(-5.5f, 1.2f, 38.5f), 0f) });
        AddKeys(clip, rig, cameras[1], new[] { new Key(3.5f, _lightTop + new Vector3(1.9f, 0.25f, -1.4f), 0f), new Key(6f, _lightTop + new Vector3(1.7f, 0.25f, -1.6f), 0f) });
        // 跳び上がる所: 信号機の横の少し下から見上げ、跳んでいくギロを追う(遠くなりすぎないように一緒に動く)
        AddKeys(clip, rig, cameras[2], new[]
        {
            new Key(6f, _lightTop + new Vector3(2.6f, -1.6f, -2.6f), 0f),
            new Key(6.9f, new Vector3(9.8f, 8.2f, 2.5f), 0f),
            new Key(7.5f, new Vector3(6.5f, 2.6f, 9.5f), 0f),
            new Key(7.9f, new Vector3(5.5f, 1.4f, 10.5f), 0f),
        });
        AddKeys(clip, rig, cameras[3], new[] { new Key(7.9f, new Vector3(-4.5f, 0.9f, 15.5f), 0f), new Key(9.9f, new Vector3(-4.8f, 1.0f, 20.5f), 0f) });
        // 警察の斜め後ろから、警察の背中側をギロが抜けていくのを映す(警察が手前の横、ギロが奥。警察でギロが隠れない向き)
        AddKeys(clip, rig, cameras[4], new[] { new Key(9.9f, new Vector3(2.8f, 1.2f, 22f), 0f), new Key(11.6f, new Vector3(2.2f, 1.25f, 23.5f), 0f) });
        AddKeys(clip, rig, cameras[5], new[] { new Key(11.6f, new Vector3(-8.5f, 1.5f, 40f), 0f), new Key(13.1f, new Vector3(-8f, 1.6f, 41f), 0f) });
        AddKeys(clip, rig, cameras[6], new[] { new Key(13.1f, new Vector3(7.5f, 1.3f, 48.5f), 0f), new Key(15f, new Vector3(7f, 1.4f, 47f), 0f) });

        // 最後: ギロの後ろから前へ回り込みながら、顔に寄る
        var orbit = new List<Key>();
        const int steps = 12;
        for (int i = 0; i <= steps; i++)
        {
            float t = i / (float)steps;
            float eased = t * t * (3f - 2f * t);
            float angle = Mathf.Lerp(20f, 180f, eased) * Mathf.Deg2Rad;   // 0度 = ギロの後ろ(+z側)、180度 = 正面(-z側)
            float radius = Mathf.Lerp(3.6f, 1.1f, eased);
            float height = Mathf.Lerp(s_giroHipsHeight, s_giroHeadHeight, eased);
            Vector3 offset = new Vector3(Mathf.Sin(angle) * radius, height, Mathf.Cos(angle) * radius);
            orbit.Add(new Key(Mathf.Lerp(15f, _totalTime, t), nearV3 + offset, 0f));
        }
        AddKeys(clip, rig, cameras[7], orbit.ToArray());

        return clip;
    }

    private static Key[] KnockKeys(Vector3 position, float yaw, float hitTime, Vector3 knock)
    {
        return new[]
        {
            new Key(0f, position, yaw),
            new Key(hitTime, position, yaw),
            new Key(hitTime + 0.35f, position + knock * 0.8f + Vector3.up * 0.6f, yaw),
            new Key(hitTime + 0.7f, position + knock, yaw),
            new Key(_totalTime, position + knock, yaw),
        };
    }

    private static void AddKeys(AnimationClip clip, Transform rig, Transform target, Key[] keys)
    {
        string path = AnimationUtility.CalculateTransformPath(target, rig);
        var x = new AnimationCurve();
        var y = new AnimationCurve();
        var z = new AnimationCurve();
        var yaw = new AnimationCurve();
        float previousYaw = keys[0].yaw;
        foreach (Key key in keys)
        {
            x.AddKey(key.time, key.position.x);
            y.AddKey(key.time, key.position.y);
            z.AddKey(key.time, key.position.z);
            float unwrapped = previousYaw + Mathf.DeltaAngle(previousYaw, key.yaw);   // 近い向きへ回る
            yaw.AddKey(key.time, unwrapped);
            previousYaw = unwrapped;
        }
        SetLinearTangents(x);
        SetLinearTangents(y);
        SetLinearTangents(z);
        SetLinearTangents(yaw);

        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalPosition.x"), x);
        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalPosition.y"), y);
        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalPosition.z"), z);
        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), "localEulerAnglesRaw.y"), yaw);

        // 置いた時点の位置も始めの位置にしておく(Timelineの外でもおかしく見えないように)
        target.localPosition = keys[0].position;
        target.localRotation = Quaternion.Euler(0f, keys[0].yaw, 0f);
    }

    private static void SetLinearTangents(AnimationCurve curve)
    {
        for (int i = 0; i < curve.length; i++)
        {
            AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.Linear);
            AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.Linear);
        }
    }

    // ========================================
    // モーション(人型のクリップ)
    // ========================================

    private static void BuildGiroMotions(TimelineAsset timeline, PlayableDirector director, Animator animator)
    {
        AnimationTrack track = CreateCharacterTrack(timeline, director, animator, "Giro Motion");
        AnimationClip jumpAir = LoadPlayerClip("Jumping.fbx", "JumpAir");
        AnimationClip jumpLand = LoadPlayerClip("Jumping.fbx", "JumpLand");
        AnimationClip jumpStart = LoadPlayerClip("Jumping.fbx", "JumpStart");
        AnimationClip idle = LoadFirstClip(_giroIdlePath);
        AnimationClip run = LoadFirstClip(_giroRunPath);
        AnimationClip ambush = LoadPlayerClip("Surprise Uppercut.fbx", "Ambush");

        AddClip(track, jumpAir, 3.5f, 0.6f, 0f);
        AddClip(track, jumpLand, 4.1f, 0.6f, 0f);
        AddClip(track, idle, 4.7f, 1.5f, 0f);
        AddClip(track, jumpStart, 6.2f, 0.35f, 0f);
        AddClip(track, jumpAir, 6.55f, 0.95f, 0f);
        AddClip(track, jumpLand, 7.5f, 0.4f, 0f);
        AddClip(track, run, 7.9f, 1.1f, 0f);
        AddClip(track, jumpStart, 9.0f, 0.15f, 0.15f);
        AddClip(track, jumpAir, 9.15f, 0.45f, 0f);
        AddClip(track, run, 9.6f, 2.0f, 0f);
        AddClip(track, ambush, 11.6f, 1.1f, 0.5f);
        AddClip(track, ambush, 12.7f, 1.1f, 0.5f);
        AddClip(track, ambush, 13.8f, 1.2f, 0.5f);
        AddClip(track, idle, 15.0f, _totalTime - 15f, 0f);
    }

    private static void BuildVillainMotions(TimelineAsset timeline, PlayableDirector director, Animator animator, float idleOffset, float hitTime, float clipOffset)
    {
        AnimationTrack track = CreateCharacterTrack(timeline, director, animator, $"{animator.transform.parent.name} Motion");
        AnimationClip idle = LoadFirstClip(_villainMotionFolder + "Anm_Villan_Idle.fbx");
        AnimationClip blow = LoadFirstClip(_villainMotionFolder + "Anm_Villan_Blow.fbx");
        AddClip(track, idle, 0f, hitTime, clipOffset + idleOffset);
        AddClip(track, blow, hitTime, _totalTime - hitTime, 0f);
    }

    private static void BuildPoliceMotions(TimelineAsset timeline, PlayableDirector director, Animator animator)
    {
        AnimationTrack track = CreateCharacterTrack(timeline, director, animator, "Police Motion");
        AddClip(track, LoadFirstClip(_villainMotionFolder + "Anm_Villan_Walk.fbx"), 0f, _totalTime, 0f);
    }

    private static AnimationTrack CreateCharacterTrack(TimelineAsset timeline, PlayableDirector director, Animator animator, string name)
    {
        AnimationTrack track = timeline.CreateTrack<AnimationTrack>(null, name);
        track.trackOffset = TrackOffset.ApplySceneOffsets;   // モデルはMoverの子のまま動かさない(位置はRigのクリップが決める)
        director.SetGenericBinding(track, animator);
        return track;
    }

    private static void BuildCameraTrack(TimelineAsset timeline, PlayableDirector director, List<(Transform cam, float start, float end)> cameras)
    {
        CinemachineTrack track = timeline.CreateTrack<CinemachineTrack>(null, "Cameras");
        foreach ((Transform cam, float start, float end) in cameras)
        {
            TimelineClip clip = track.CreateClip<CinemachineShot>();
            clip.start = start;
            clip.duration = end - start;
            clip.displayName = cam.name;
            CinemachineShot shot = (CinemachineShot)clip.asset;
            shot.VirtualCamera.exposedName = GUID.Generate().ToString();
            director.SetReferenceValue(shot.VirtualCamera.exposedName, cam.GetComponent<CinemachineCamera>());
        }
    }

    private static TimelineClip AddClip(AnimationTrack track, AnimationClip clip, float start, float duration, float clipIn)
    {
        TimelineClip timelineClip = track.CreateClip(clip);
        timelineClip.start = start;
        timelineClip.duration = duration;
        timelineClip.clipIn = clipIn;
        if (timelineClip.asset is AnimationPlayableAsset asset) asset.removeStartOffset = true;
        return timelineClip;
    }

    private static AnimationClip LoadPlayerClip(string file, string clipName)
    {
        AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(_playerMotionFolder + file).OfType<AnimationClip>().FirstOrDefault(c => c.name == clipName);
        if (clip == null) Debug.LogError($"[CSED_OpeningMovieBuilder] {file} に {clipName} がありません");
        return clip;
    }

    private static AnimationClip LoadFirstClip(string path)
    {
        AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__preview__"));
        if (clip == null) Debug.LogError($"[CSED_OpeningMovieBuilder] {path} にクリップがありません");
        return clip;
    }

    // ========================================
    // アセット
    // ========================================

    private static TimelineAsset LoadOrCreateTimeline()
    {
        TimelineAsset timeline = AssetDatabase.LoadAssetAtPath<TimelineAsset>(_timelinePath);
        if (timeline != null) return timeline;

        timeline = ScriptableObject.CreateInstance<TimelineAsset>();
        AssetDatabase.CreateAsset(timeline, _timelinePath);
        return timeline;
    }

    // トラックと、前に作った位置のクリップ(サブアセット)を消す
    private static void ClearTimeline(TimelineAsset timeline)
    {
        foreach (TrackAsset track in timeline.GetRootTracks().ToList()) timeline.DeleteTrack(track);
        foreach (Object sub in AssetDatabase.LoadAllAssetRepresentationsAtPath(_timelinePath))
        {
            if (sub is AnimationClip) Object.DestroyImmediate(sub, true);
        }
    }

    private static void AddSubAsset(TimelineAsset timeline, AnimationClip clip)
    {
        clip.hideFlags = HideFlags.HideInHierarchy;
        AssetDatabase.AddObjectToAsset(clip, timeline);
    }

    private static Material LoadOrCreateLaserMaterial()
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(_laserMaterialPath);
        if (material == null)
        {
            material = new Material(Shader.Find("HDRP/Unlit"));
            AssetDatabase.CreateAsset(material, _laserMaterialPath);
        }
        material.SetColor("_UnlitColor", new Color(1f, 0.08f, 0.08f, 1f));
        material.SetColor("_EmissiveColor", new Color(1f, 0.05f, 0.05f) * 6f);
        HDMaterial.ValidateMaterial(material);
        EditorUtility.SetDirty(material);
        return material;
    }

    private static Bounds GetBounds(GameObject target)
    {
        Renderer[] renderers = target.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) return new Bounds(target.transform.position, Vector3.one);

        Bounds bounds = renderers[0].bounds;
        foreach (Renderer renderer in renderers) bounds.Encapsulate(renderer.bounds);
        return bounds;
    }

    private static Transform CreateChild(Transform parent, string name, Vector3 localPosition = default)
    {
        Transform child = new GameObject(name).transform;
        child.SetParent(parent, false);
        child.localPosition = localPosition;
        return child;
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;

        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }
}
