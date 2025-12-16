using System;
using System.Linq;
using Leap;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// Leap Motion 滑动手势检测器组件
/// 支持左右手独立检测，支持快速划过场景
/// </summary>
public class LeapSwipeDetector : MonoBehaviour
{
    // Leap Motion 控制器
    private Controller leapController;

    // 配置参数
    [Header("Swipe Detection Settings")]
    [Tooltip("滑动最小距离（米）")]
    public float SwipeThreshold = 0.03f;

    [Tooltip("滑动速度阈值（米/秒）")]
    public float SwipeSpeedThreshold = 0.15f;

    [Tooltip("滑动冷却时间（秒）")]
    public float SwipeCooldown = 0.5f;

    [Tooltip("手掌张开的GrabStrength阈值")]
    public float HandOpenThreshold = 0.3f;

    [Tooltip("手部丢失后的滑动判定时间窗口（秒）")]
    public float SwipeDetectionWindowAfterLost = 0.15f;

    [Tooltip("是否启用单手模式（只有单手时才检测滑动，双手同时存在时忽略）")]
    public bool SingleHandMode = true;

    [Header("Logging Settings")]
    [Tooltip("是否记录滑动日志")]
    public bool LogSwipes = true;

    [Tooltip("是否记录详细调试信息")]
    public bool LogSwipeDebug = false;

    [Tooltip("调试日志采样间隔（秒）")]
    public float DebugLogInterval = 0.2f;

    [Header("Events")]
    public SwipeEvent OnLeftSwipe = new SwipeEvent();
    public SwipeEvent OnRightSwipe = new SwipeEvent();
    public SwipeDetailEvent OnSwipeDetected = new SwipeDetailEvent();

    // 左手状态
    private Vector3 leftHandStartPos = Vector3.zero;
    private bool leftHandTracking = false;
    private float leftHandStartTime = 0f;
    private float leftSwipeLastTriggerTime = -999f;
    private Vector3 leftHandLastPos = Vector3.zero;
    private float leftHandLostTime = -999f;

    // 右手状态
    private Vector3 rightHandStartPos = Vector3.zero;
    private bool rightHandTracking = false;
    private float rightHandStartTime = 0f;
    private float rightSwipeLastTriggerTime = -999f;
    private Vector3 rightHandLastPos = Vector3.zero;
    private float rightHandLostTime = -999f;

    // 调试日志采样
    private float lastDebugLogTime = 0f;

    private void Start()
    {
        leapController = new Controller();
    }

    private void Update()
    {
        if (leapController == null)
            return;

        Frame frame = leapController.Frame();
        if (frame == null)
            return;

        Hand leftHand = frame.Hands.FirstOrDefault(hand => hand.IsLeft);
        Hand rightHand = frame.Hands.FirstOrDefault(hand => hand.IsRight);

        Vector3 leftPalm = leftHand != null ? LeapToUnity(leftHand.PalmPosition) : Vector3.zero;
        Vector3 rightPalm = rightHand != null ? LeapToUnity(rightHand.PalmPosition) : Vector3.zero;

        DetectSwipe(leftHand, rightHand, leftPalm, rightPalm);
    }

    private void OnDestroy()
    {
        if (leapController != null)
        {
            leapController.Dispose();
        }
    }

    private Vector3 LeapToUnity(Vector3 leapVector)
    {
        return new Vector3(leapVector.x, leapVector.y, -leapVector.z);
    }

    /// <summary>
    /// 检测滑动手势
    /// </summary>
    private void DetectSwipe(Hand leftHand, Hand rightHand, Vector3 leftPalm, Vector3 rightPalm)
    {
        float currentTime = Time.time;
        bool shouldLogDebug = LogSwipeDebug && (currentTime - lastDebugLogTime >= DebugLogInterval);

        if (shouldLogDebug)
        {
            lastDebugLogTime = currentTime;
        }

        // 单手模式检查：如果启用了单手模式且检测到双手同时存在，则忽略滑动检测
        if (SingleHandMode && leftHand != null && rightHand != null)
        {
            if (shouldLogDebug)
            {
                Debug.Log("[单手模式] 检测到双手同时存在，忽略滑动检测");
            }
            // 重置双手的跟踪状态
            leftHandTracking = false;
            rightHandTracking = false;
            return;
        }

        // 检测左手
        DetectHandSwipe(
            leftHand,
            leftPalm,
            ref leftHandTracking,
            ref leftHandStartPos,
            ref leftHandStartTime,
            ref leftSwipeLastTriggerTime,
            ref leftHandLastPos,
            ref leftHandLostTime,
            SwipeHand.Left,
            currentTime,
            shouldLogDebug
        );

        // 检测右手
        DetectHandSwipe(
            rightHand,
            rightPalm,
            ref rightHandTracking,
            ref rightHandStartPos,
            ref rightHandStartTime,
            ref rightSwipeLastTriggerTime,
            ref rightHandLastPos,
            ref rightHandLostTime,
            SwipeHand.Right,
            currentTime,
            shouldLogDebug
        );
    }

    private void DetectHandSwipe(
        Hand hand,
        Vector3 palmPos,
        ref bool isTracking,
        ref Vector3 startPos,
        ref float startTime,
        ref float lastTriggerTime,
        ref Vector3 lastPos,
        ref float lostTime,
        SwipeHand handType,
        float currentTime,
        bool shouldLogDebug
    )
    {
        string handName = handType == SwipeHand.Left ? "左手" : "右手";

        if (hand != null)
        {
            float grabStrength = hand.GrabStrength;
            bool handOpen = grabStrength < HandOpenThreshold;

            if (shouldLogDebug)
            {
                Debug.Log(
                    $"[{handName}状态] 位置: {palmPos}, GrabStrength: {grabStrength:F3}, 张开: {handOpen}, 跟踪中: {isTracking}"
                );
            }

            if (handOpen)
            {
                if (!isTracking)
                {
                    // 检查冷却时间
                    if (currentTime - lastTriggerTime < SwipeCooldown)
                    {
                        if (shouldLogDebug)
                        {
                            Debug.Log(
                                $"[{handName}] 冷却中, 剩余: {(SwipeCooldown - (currentTime - lastTriggerTime)):F2}s"
                            );
                        }
                    }
                    else
                    {
                        // 开始跟踪
                        startPos = palmPos;
                        startTime = currentTime;
                        isTracking = true;

                        if (shouldLogDebug)
                        {
                            Debug.Log($"[{handName}] 开始跟踪, 起始位置: {startPos}");
                        }
                    }
                }
                else
                {
                    // 持续跟踪，检查是否完成滑动
                    Vector3 delta = palmPos - startPos;
                    float horizontalDistance = Mathf.Abs(delta.x);
                    float timeElapsed = currentTime - startTime;

                    if (shouldLogDebug)
                    {
                        Debug.Log(
                            $"[{handName}跟踪] 时间: {timeElapsed:F2}s, X: {delta.x:F4}m, Y: {delta.y:F4}m, Z: {delta.z:F4}m"
                        );
                    }

                    // 检查水平滑动
                    if (timeElapsed > 0.05f && horizontalDistance > SwipeThreshold)
                    {
                        float speed = horizontalDistance / timeElapsed;

                        if (shouldLogDebug)
                        {
                            Debug.Log(
                                $"[{handName}滑动检测] 距离: {horizontalDistance:F4}m, 速度: {speed:F3}m/s, 阈值: {SwipeSpeedThreshold}m/s"
                            );
                        }

                        if (speed >= SwipeSpeedThreshold)
                        {
                            SwipeDirection direction =
                                delta.x > 0 ? SwipeDirection.Right : SwipeDirection.Left;
                            TriggerSwipe(
                                direction,
                                handType,
                                horizontalDistance,
                                speed,
                                timeElapsed,
                                false
                            );

                            isTracking = false;
                            lastTriggerTime = currentTime;
                        }
                    }

                    // 超时重置
                    if (timeElapsed > 2f)
                    {
                        if (shouldLogDebug)
                        {
                            Debug.Log($"[{handName}] 跟踪超时重置");
                        }
                        isTracking = false;
                    }
                }

                // 记录最后位置
                lastPos = palmPos;
            }
            else
            {
                if (isTracking && shouldLogDebug)
                {
                    Debug.Log($"[{handName}] 手掌闭合，重置跟踪 (GrabStrength: {grabStrength:F3})");
                }
                isTracking = false;
            }
        }
        else
        {
            // 手部丢失，检查是否在跟踪中且达到滑动条件（快速划过检测）
            if (isTracking)
            {
                float timeSinceLost = currentTime - lostTime;

                // 如果手部刚丢失，检查是否是快速划过
                if (timeSinceLost < SwipeDetectionWindowAfterLost)
                {
                    Vector3 delta = lastPos - startPos;
                    float horizontalDistance = Mathf.Abs(delta.x);
                    float timeElapsed = currentTime - startTime;

                    if (horizontalDistance > SwipeThreshold && timeElapsed > 0.05f)
                    {
                        float speed = horizontalDistance / timeElapsed;

                        if (speed >= SwipeSpeedThreshold)
                        {
                            SwipeDirection direction =
                                delta.x > 0 ? SwipeDirection.Right : SwipeDirection.Left;
                            TriggerSwipe(
                                direction,
                                handType,
                                horizontalDistance,
                                speed,
                                timeElapsed,
                                true
                            );

                            lastTriggerTime = currentTime;
                        }
                    }
                }

                if (shouldLogDebug)
                {
                    Debug.Log($"[{handName}] 丢失，重置跟踪");
                }
                isTracking = false;
            }

            lostTime = currentTime;
        }
    }

    private void TriggerSwipe(
        SwipeDirection direction,
        SwipeHand hand,
        float distance,
        float speed,
        float? duration = null,
        bool isSwipeThrough = false
    )
    {
        string handName = hand == SwipeHand.Left ? "左手" : "右手";
        string directionName = direction == SwipeDirection.Left ? "左滑" : "右滑";
        string swipeType = isSwipeThrough ? "划过" : "滑动";
        string color = isSwipeThrough ? "cyan" : "green";

        if (LogSwipes)
        {
            if (duration.HasValue)
            {
                Debug.Log(
                    $"<color={color}>[✓ {handName}{swipeType}] 方向: {directionName}, 距离: {distance:F3}m, 速度: {speed:F2}m/s, 耗时: {duration:F2}s</color>"
                );
            }
            else
            {
                Debug.Log(
                    $"<color={color}>[✓ {handName}{swipeType}] 方向: {directionName}, 距离: {distance:F3}m, 速度: {speed:F2}m/s</color>"
                );
            }
        }

        // 触发事件
        OnSwipeDetected?.Invoke(
            new SwipeEventData
            {
                direction = direction,
                hand = hand,
                distance = distance,
                speed = speed,
                duration = duration ?? 0f,
                isSwipeThrough = isSwipeThrough
            }
        );

        // 触发简化事件
        if (hand == SwipeHand.Left)
        {
            OnLeftSwipe?.Invoke(direction);
        }
        else
        {
            OnRightSwipe?.Invoke(direction);
        }
    }

    /// <summary>
    /// 重置所有跟踪状态
    /// </summary>
    public void Reset()
    {
        leftHandTracking = false;
        rightHandTracking = false;
        leftSwipeLastTriggerTime = -999f;
        rightSwipeLastTriggerTime = -999f;
    }
}

/// <summary>
/// 滑动方向
/// </summary>
public enum SwipeDirection
{
    Left,
    Right
}

/// <summary>
/// 滑动的手
/// </summary>
public enum SwipeHand
{
    Left,
    Right
}

/// <summary>
/// 滑动事件数据
/// </summary>
[Serializable]
public struct SwipeEventData
{
    public SwipeDirection direction;
    public SwipeHand hand;
    public float distance;
    public float speed;
    public float duration;
    public bool isSwipeThrough;
}

/// <summary>
/// 滑动事件（仅包含方向）
/// </summary>
[Serializable]
public class SwipeEvent : UnityEvent<SwipeDirection> { }

/// <summary>
/// 滑动详细事件（包含完整数据）
/// </summary>
[Serializable]
public class SwipeDetailEvent : UnityEvent<SwipeEventData> { }
