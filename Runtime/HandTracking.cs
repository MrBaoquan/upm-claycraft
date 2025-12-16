using System.Linq;
using Leap;
using UnityEngine;

public class HandTracking : MonoBehaviour
{
    private Controller leapController;

    [SerializeField]
    private DynamicVertexScaler potteryScaler;

    [SerializeField]
    private Transform rightIndicator;

    [SerializeField]
    private Transform leftIndicator;

    [Header("Indicator Settings")]
    [Tooltip("是否显示Indicator")]
    public bool showIndicators = true;

    public float indicatorRadius = 0.03f;
    public float indicatorOffset = 0.015f;
    public Color indicatorColor = new Color(1f, 0.5f, 0f, 0.85f);

    [Header("Camera Reference")]
    public Camera mainCamera;

    // UI屏幕坐标和手势状态（供外部访问）
    public Vector2 RightIndicatorScreenPos { get; private set; }
    public Vector2 LeftIndicatorScreenPos { get; private set; }
    public bool IsLeftHandGrabbing { get; private set; }
    public bool IsRightHandGrabbing { get; private set; }

    [Header("Gesture Settings")]
    [Tooltip("是否启用手势控制")]
    public bool enableGestureControl = true;

    public float stretchSensitivity = 1.25f;
    public float verticalSensitivity = 1.2f;
    public float stretchDeadZone = 0.0015f; // meters
    public float verticalDeadZone = 0.0008f; // meters
    public bool logGestures = true;

    [Tooltip("水平拉伸是否需要握拳")]
    public bool stretchRequiresGrab = true;

    [Tooltip("垂直移动是否需要握拳")]
    public bool verticalRequiresGrab = false;

    [Range(0f, 1f)]
    public float grabThreshold = 0.75f;

    [Range(0f, 1f)]
    public float releaseThreshold = 0.55f;

    [Header("Swipe Detection")]
    [Tooltip("滑动检测器组件（可选）")]
    public LeapSwipeDetector swipeDetector;

    [Header("Height Mapping")]
    public Vector2 heightOffsetRange = new Vector2(-0.04f, 0.04f);

    [Header("Leap Reference Center")]
    public Vector3 leapReferenceCenter = new Vector3(0f, 0.3f, 0f);

    [Header("Palm Orientation")]
    [Range(0f, 1f)]
    public float palmAlignmentThreshold = 0.45f;

    [Range(0f, 1f)]
    public float orientationSmoothing = 0.35f;

    [Range(1, 5)]
    public int poseConfirmationFrames = 2;

    private bool hasReferenceAnchor = false;
    private float referenceStretchDistance;
    private float previousStretchOffset;
    private float previousVerticalOffset;
    private InteractionMode currentMode = InteractionMode.None;
    private Vector3 smoothedLeftPalmNormal = Vector3.zero;
    private Vector3 smoothedRightPalmNormal = Vector3.zero;
    private int stretchPoseFrameCount = 0;
    private int verticalPoseFrameCount = 0;

    // Indicator 位置缓存，用于平滑过渡
    private InteractionMode lastIndicatorMode = InteractionMode.None;
    private float indicatorModeTransition = 0f;
    private const float INDICATOR_TRANSITION_SPEED = 5f; // 过渡速度

    private enum InteractionMode
    {
        None,
        Stretch,
        Vertical,
    }

    void Start()
    {
        leapController = new Controller(); // 初始化 Leap Motion 控制器

        if (mainCamera == null)
        {
            mainCamera = Camera.main;
        }

        // 如果没有指定滑动检测器，尝试从同一GameObject获取或创建一个
        if (swipeDetector == null)
        {
            swipeDetector = GetComponent<LeapSwipeDetector>();
            if (swipeDetector == null)
            {
                swipeDetector = gameObject.AddComponent<LeapSwipeDetector>();
            }
        }

        // 订阅滑动事件
        if (swipeDetector != null)
        {
            swipeDetector.OnSwipeDetected.AddListener(OnSwipeDetectedHandler);
        }

        EnsureIndicatorInstances();
    }

    void Update()
    {
        if (!enableGestureControl)
        {
            HideIndicators();
            return;
        }

        if (potteryScaler == null)
        {
            HideIndicators();
            return;
        }

        // 获取当前帧数据
        Frame frame = leapController.Frame();

        if (frame == null)
        {
            ResetGestureCache();
            HideIndicators();
            return;
        }

        Hand leftHand = frame.Hands.FirstOrDefault(hand => hand.IsLeft);
        Hand rightHand = frame.Hands.FirstOrDefault(hand => hand.IsRight);

        if (leftHand == null || rightHand == null)
        {
            ResetGestureCache();
            HideIndicators();
            return;
        }

        Vector3 leftPalm = LeapToUnity(leftHand.PalmPosition);
        Vector3 rightPalm = LeapToUnity(rightHand.PalmPosition);
        UpdatePalmNormals(leftHand, rightHand);

        // 更新握拳状态（供外部访问）
        IsLeftHandGrabbing = leftHand.GrabStrength >= grabThreshold;
        IsRightHandGrabbing = rightHand.GrabStrength >= grabThreshold;

        float averageHeight = (leftPalm.y + rightPalm.y) * 0.5f;
        float verticalOffset = averageHeight - leapReferenceCenter.y;
        float heightFactor = CalculateHeightFactor(verticalOffset);

        // 先检测姿势模式（在更新indicator之前）
        InteractionMode detectedMode = DecideMode(leftHand, rightHand, leftPalm, rightPalm);

        // 更新左右两侧indicator的位置和屏幕坐标（使用检测到的模式）
        UpdateIndicators(heightFactor, detectedMode);

        // 根据配置决定是否需要握拳
        bool needsGrab = false;
        if (detectedMode == InteractionMode.Stretch && stretchRequiresGrab)
        {
            needsGrab = true;
        }
        else if (detectedMode == InteractionMode.Vertical && verticalRequiresGrab)
        {
            needsGrab = true;
        }

        bool handsClosed = needsGrab ? AreHandsClosed(leftHand, rightHand) : true;

        if (!handsClosed)
        {
            if (hasReferenceAnchor)
            {
                ResetGestureCache();
            }
            return;
        }

        if (!hasReferenceAnchor)
        {
            EstablishReference(leftPalm, rightPalm);
            return;
        }

        // Debug.Log($"Left Palm: {leftPalm}, Right Palm: {rightPalm}");
        currentMode = detectedMode;

        if (currentMode == InteractionMode.Stretch)
        {
            HandleStretchGesture(leftPalm, rightPalm, heightFactor);
        }
        else if (currentMode == InteractionMode.Vertical)
        {
            HandleVerticalGesture(verticalOffset);
        }
        else
        {
            previousStretchOffset = 0f;
            previousVerticalOffset = verticalOffset;
        }
    }

    void OnDestroy()
    {
        leapController.Dispose(); // 释放 Leap Motion 控制器资源
    }

    private void HandleStretchGesture(Vector3 leftPalm, Vector3 rightPalm, float heightFactor)
    {
        Debug.Log("Handling stretch gesture" + leftPalm + " - " + rightPalm);
        Vector2 leftXZ = new Vector2(leftPalm.x, leftPalm.z);
        Vector2 rightXZ = new Vector2(rightPalm.x, rightPalm.z);
        float currentDistance = Vector2.Distance(leftXZ, rightXZ);

        float stretchOffset = currentDistance - referenceStretchDistance;
        float delta = stretchOffset - previousStretchOffset;
        if (Mathf.Abs(delta) > stretchDeadZone)
        {
            potteryScaler.ApplyThicknessDeltaAtHeight(delta * stretchSensitivity, heightFactor);

            if (logGestures)
            {
                Debug.Log(
                    $"Stretch offset: {stretchOffset:F4} m, delta: {delta:F4} m, heightFactor: {heightFactor:F2}"
                );
            }
        }

        previousStretchOffset = stretchOffset;
    }

    private void HandleVerticalGesture(float verticalOffset)
    {
        float deltaY = verticalOffset - previousVerticalOffset;
        if (Mathf.Abs(deltaY) > verticalDeadZone)
        {
            potteryScaler.ApplyHeightDelta(deltaY * verticalSensitivity);

            if (logGestures)
            {
                Debug.Log($"Vertical offset: {verticalOffset:F4} m, delta: {deltaY:F4} m");
            }
        }

        previousVerticalOffset = verticalOffset;
    }

    private Vector3 LeapToUnity(Vector3 leapVector)
    {
        // LeapUnity SDK 已经提供米制坐标，这里只需要反转 Z 轴，无需再次缩放
        return new Vector3(leapVector.x, leapVector.y, -leapVector.z);
    }

    private void ResetGestureCache()
    {
        if (potteryScaler == null)
        {
            potteryScaler = FindFirstObjectByType<DynamicVertexScaler>();
        }
        hasReferenceAnchor = false;
        previousStretchOffset = 0f;
        previousVerticalOffset = 0f;
        referenceStretchDistance = 0f;
        currentMode = InteractionMode.None;
        stretchPoseFrameCount = 0;
        verticalPoseFrameCount = 0;
        smoothedLeftPalmNormal = Vector3.zero;
        smoothedRightPalmNormal = Vector3.zero;
    }

    private void EstablishReference(Vector3 leftPalm, Vector3 rightPalm)
    {
        referenceStretchDistance = Vector2.Distance(
            new Vector2(leftPalm.x, leftPalm.z),
            new Vector2(rightPalm.x, rightPalm.z)
        );
        previousStretchOffset = 0f;
        previousVerticalOffset = ((leftPalm.y + rightPalm.y) * 0.5f) - leapReferenceCenter.y;
        hasReferenceAnchor = true;
        currentMode = InteractionMode.None;
        stretchPoseFrameCount = 0;
        verticalPoseFrameCount = 0;
    }

    private bool AreHandsClosed(Hand leftHand, Hand rightHand)
    {
        bool leftClosed = leftHand.GrabStrength >= grabThreshold;
        bool rightClosed = rightHand.GrabStrength >= grabThreshold;

        if (hasReferenceAnchor)
        {
            leftClosed = leftHand.GrabStrength >= releaseThreshold ? true : leftClosed;
            rightClosed = rightHand.GrabStrength >= releaseThreshold ? true : rightClosed;
        }

        return leftClosed && rightClosed;
    }

    private float CalculateHeightFactor(float verticalOffset)
    {
        if (heightOffsetRange.x >= heightOffsetRange.y - 0.0001f)
        {
            return 0.5f;
        }

        return Mathf.Clamp01(
            Mathf.InverseLerp(heightOffsetRange.x, heightOffsetRange.y, verticalOffset)
        );
    }

    private void UpdateIndicators(float heightFactor, InteractionMode detectedMode)
    {
        if (
            rightIndicator == null
            || leftIndicator == null
            || potteryScaler == null
            || mainCamera == null
        )
            return;

        // 直接使用检测到的模式（无论是否握拳）
        InteractionMode indicatorMode = detectedMode;

        // 平滑模式切换，避免跳动
        if (indicatorMode != lastIndicatorMode)
        {
            lastIndicatorMode = indicatorMode;
            indicatorModeTransition = 0f;
        }
        else
        {
            indicatorModeTransition = Mathf.Min(
                1f,
                indicatorModeTransition + Time.deltaTime * INDICATOR_TRANSITION_SPEED
            );
        }

        // 移除这个会导致延迟的逻辑，直接更新位置
        // 如果需要防止抖动，可以在DecideMode中通过poseConfirmationFrames实现

        // 根据确定的模式决定heightFactor
        float targetHeightFactor = heightFactor;

        if (indicatorMode == InteractionMode.None)
        {
            return;
        }
        if (indicatorMode == InteractionMode.Vertical)
        {
            targetHeightFactor = 1.0f; // 1.0表示最高点（瓶口）
        }

        if (!potteryScaler.TryGetSurfacePoint(targetHeightFactor, out Vector3 surfacePoint))
        {
            HideIndicators();
            return;
        }

        Vector3 center = potteryScaler.transform.position;

        // 获取相机的右方向（屏幕空间的右侧）
        Vector3 cameraRight = mainCamera.transform.right;

        // 计算模型在targetHeightFactor高度的大致半径
        float modelRadius = Vector3.Distance(
            surfacePoint,
            new Vector3(center.x, surfacePoint.y, center.z)
        );

        // 右侧indicator：沿相机右方向偏移
        Vector3 rightPos =
            new Vector3(center.x, surfacePoint.y, center.z)
            + cameraRight * (modelRadius + indicatorOffset);
        rightIndicator.position = rightPos;
        rightIndicator.up = cameraRight;
        rightIndicator.localScale = Vector3.one * indicatorRadius * 2f;

        // 左侧indicator：沿相机左方向偏移
        Vector3 leftPos =
            new Vector3(center.x, surfacePoint.y, center.z)
            - cameraRight * (modelRadius + indicatorOffset);
        leftIndicator.position = leftPos;
        leftIndicator.up = -cameraRight;
        leftIndicator.localScale = Vector3.one * indicatorRadius * 2f;

        // 转换为屏幕坐标（始终计算）
        Vector3 rightScreenPos3D = mainCamera.WorldToScreenPoint(rightPos);
        Vector3 leftScreenPos3D = mainCamera.WorldToScreenPoint(leftPos);

        RightIndicatorScreenPos = new Vector2(rightScreenPos3D.x, rightScreenPos3D.y);
        LeftIndicatorScreenPos = new Vector2(leftScreenPos3D.x, leftScreenPos3D.y);

        // 根据showIndicators控制显示/隐藏
        if (showIndicators)
        {
            if (!rightIndicator.gameObject.activeSelf)
                rightIndicator.gameObject.SetActive(true);
            if (!leftIndicator.gameObject.activeSelf)
                leftIndicator.gameObject.SetActive(true);
        }
        else
        {
            if (rightIndicator.gameObject.activeSelf)
                rightIndicator.gameObject.SetActive(false);
            if (leftIndicator.gameObject.activeSelf)
                leftIndicator.gameObject.SetActive(false);
        }
    }

    private void HideIndicators()
    {
        if (rightIndicator != null && rightIndicator.gameObject.activeSelf)
        {
            rightIndicator.gameObject.SetActive(false);
        }
        if (leftIndicator != null && leftIndicator.gameObject.activeSelf)
        {
            leftIndicator.gameObject.SetActive(false);
        }

        // 重置屏幕坐标
        RightIndicatorScreenPos = Vector2.zero;
        LeftIndicatorScreenPos = Vector2.zero;
    }

    private void EnsureIndicatorInstances()
    {
        if (rightIndicator == null)
        {
            GameObject rightSphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            rightSphere.name = "RightIndicator";
            rightSphere.transform.localScale = Vector3.one * indicatorRadius * 2f;
            var renderer = rightSphere.GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.material = new Material(Shader.Find("Standard"));
                renderer.material.color = indicatorColor;
            }

            var collider = rightSphere.GetComponent<Collider>();
            if (collider != null)
            {
                Destroy(collider);
            }

            rightSphere.SetActive(false);
            rightIndicator = rightSphere.transform;
        }

        if (leftIndicator == null)
        {
            GameObject leftSphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            leftSphere.name = "LeftIndicator";
            leftSphere.transform.localScale = Vector3.one * indicatorRadius * 2f;
            var renderer = leftSphere.GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.material = new Material(Shader.Find("Standard"));
                renderer.material.color = new Color(
                    indicatorColor.r,
                    indicatorColor.g,
                    indicatorColor.b,
                    indicatorColor.a
                );
            }

            var collider = leftSphere.GetComponent<Collider>();
            if (collider != null)
            {
                Destroy(collider);
            }

            leftSphere.SetActive(false);
            leftIndicator = leftSphere.transform;
        }
    }

    private InteractionMode DecideMode(
        Hand leftHand,
        Hand rightHand,
        Vector3 leftPalm,
        Vector3 rightPalm
    )
    {
        int confirmationFrames = Mathf.Max(1, poseConfirmationFrames);

        bool inwardPose = ArePalmsFacingEachOther(leftHand, rightHand, leftPalm, rightPalm);
        bool downwardPose = ArePalmsFacingDownward(leftHand, rightHand);

        // 优先判断：如果两种姿势都检测到，选择更明确的一个
        // 通过增加而不是减少来更新计数器，避免快速切换
        if (downwardPose)
        {
            verticalPoseFrameCount = Mathf.Min(verticalPoseFrameCount + 1, confirmationFrames);
            // 只有在明确不是朝下姿势时才减少stretch计数
            if (!inwardPose)
            {
                stretchPoseFrameCount = Mathf.Max(stretchPoseFrameCount - 1, 0);
            }
        }
        else if (inwardPose)
        {
            stretchPoseFrameCount = Mathf.Min(stretchPoseFrameCount + 1, confirmationFrames);
            verticalPoseFrameCount = Mathf.Max(verticalPoseFrameCount - 1, 0);
        }
        else
        {
            // 两种姿势都不明确时，才减少计数器
            stretchPoseFrameCount = Mathf.Max(stretchPoseFrameCount - 1, 0);
            verticalPoseFrameCount = Mathf.Max(verticalPoseFrameCount - 1, 0);
        }

        // 垂直姿势优先级更高（如果同时满足，选择垂直）
        if (verticalPoseFrameCount >= confirmationFrames)
        {
            return InteractionMode.Vertical;
        }

        if (stretchPoseFrameCount >= confirmationFrames)
        {
            return InteractionMode.Stretch;
        }

        return InteractionMode.None;
    }

    private bool ArePalmsFacingEachOther(
        Hand leftHand,
        Hand rightHand,
        Vector3 leftPalm,
        Vector3 rightPalm
    )
    {
        Vector3 directionLeftToRight = rightPalm - leftPalm;
        if (directionLeftToRight.sqrMagnitude < 0.0001f)
        {
            return false;
        }

        Vector3 normalizedDirection = directionLeftToRight.normalized;
        Vector3 leftNormal = GetSmoothedPalmNormal(leftHand, smoothedLeftPalmNormal);
        Vector3 rightNormal = GetSmoothedPalmNormal(rightHand, smoothedRightPalmNormal);

        float leftDot = Vector3.Dot(leftNormal, normalizedDirection);
        float rightDot = Vector3.Dot(rightNormal, -normalizedDirection);

        bool isInward = leftDot >= palmAlignmentThreshold && rightDot >= palmAlignmentThreshold;

        // 排他性检查：如果手掌主要朝下，则不认为是相向
        float leftDownDot = Vector3.Dot(leftNormal, Vector3.down);
        float rightDownDot = Vector3.Dot(rightNormal, Vector3.down);
        bool notDownward = leftDownDot < 0.5f && rightDownDot < 0.5f;

        return isInward && notDownward;
    }

    private bool ArePalmsFacingDownward(Hand leftHand, Hand rightHand)
    {
        // 使用更低的阈值，更容易检测到朝下姿势
        float downwardThreshold = 0.5f; // 直接使用0.5，表示与Vector3.down的夹角小于60度
        Vector3 leftNormal = GetSmoothedPalmNormal(leftHand, smoothedLeftPalmNormal);
        Vector3 rightNormal = GetSmoothedPalmNormal(rightHand, smoothedRightPalmNormal);

        float leftDot = Vector3.Dot(leftNormal, Vector3.down);
        float rightDot = Vector3.Dot(rightNormal, Vector3.down);

        bool leftDown = leftDot >= downwardThreshold;
        bool rightDown = rightDot >= downwardThreshold;

        // 确保不是相向姿势（增加排他性）
        // 如果手掌法线主要指向对方，则不认为是朝下
        float horizontalComponent = Mathf.Max(Mathf.Abs(leftNormal.x), Mathf.Abs(rightNormal.x));
        bool notInward = horizontalComponent < 0.7f; // 水平分量不太大

        return leftDown && rightDown && notInward;
    }

    private void UpdatePalmNormals(Hand leftHand, Hand rightHand)
    {
        if (leftHand != null)
        {
            Vector3 leftNormal = LeapToUnity(leftHand.PalmNormal).normalized;
            smoothedLeftPalmNormal = SmoothDirection(smoothedLeftPalmNormal, leftNormal);
        }

        if (rightHand != null)
        {
            Vector3 rightNormal = LeapToUnity(rightHand.PalmNormal).normalized;
            smoothedRightPalmNormal = SmoothDirection(smoothedRightPalmNormal, rightNormal);
        }
    }

    private Vector3 SmoothDirection(Vector3 current, Vector3 target)
    {
        if (target == Vector3.zero)
        {
            return current;
        }

        if (current == Vector3.zero || orientationSmoothing <= 0f)
        {
            return target;
        }

        if (orientationSmoothing >= 0.99f)
        {
            return current;
        }

        float lerpFactor = 1f - Mathf.Clamp01(orientationSmoothing);
        return Vector3.Slerp(current, target, lerpFactor);
    }

    private Vector3 GetSmoothedPalmNormal(Hand hand, Vector3 cachedNormal)
    {
        if (cachedNormal != Vector3.zero)
        {
            return cachedNormal;
        }

        if (hand == null)
        {
            return Vector3.zero;
        }

        return LeapToUnity(hand.PalmNormal).normalized;
    }

    /// <summary>
    /// 滑动事件处理器
    /// </summary>
    private void OnSwipeDetectedHandler(SwipeEventData eventData)
    {
        // 在这里处理滑动事件
        // 例如：切换场景、触发UI动画等
        string handName = eventData.hand == SwipeHand.Left ? "左手" : "右手";
        string directionName = eventData.direction == SwipeDirection.Left ? "左滑" : "右滑";

        if (logGestures)
        {
            Debug.Log($"[HandTracking] 检测到{handName}{directionName}");
        }
    }
}
