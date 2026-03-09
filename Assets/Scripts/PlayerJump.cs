// ============================================================
// PlayerJump.cs — Unity 6.3 · 3D 蓄力跳跃 + 计分
// 新 Input System (InputAction) + 旧 Input 兼容
// Rigidbody (3D)，碰撞地面检测，适配微信小游戏 (WebGL)
// ============================================================
//
// ▸ 挂载步骤:
//   1. 将此脚本挂到玩家 GameObject 上
//   2. 确保玩家有 Rigidbody（Use Gravity 勾选）
//   3. 确保玩家有 Collider（如 SphereCollider / BoxCollider）
//   4. 确保地面也有 Collider
//   5. （可选）Canvas 下创建 Slider 拖到 chargeBarSlider
//   6. （可选）创建 TextMeshProUGUI 拖到 scoreText
// ============================================================

using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using System.Collections;
using System.Collections.Generic;
using TMPro;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

public class PlayerJump : MonoBehaviour
{
    [Header("跳跃参数")]
    [SerializeField] private float chargeTime = 1.5f;
    [Tooltip("跳跃飞行时间（秒）")]
    [SerializeField] private float jumpDuration = 0.25f;
    [Tooltip("跳跃弧线额外高度")]
    [SerializeField] private float jumpArcHeight = 2f;
    [Header("死亡")]
    [Tooltip("低于此 Y 坐标时重新加载场景")]
    [SerializeField] private float deathY = -5f;

    [Header("UI")]
    [SerializeField] private Slider chargeBarSlider;
    [SerializeField] private TMP_Text scoreText;

    [Header("计分")]
    [SerializeField] private float scoreMultiplier = 10f;

    [Header("朝向/鸟嘴")]
    [Tooltip("鸟嘴/朝向指示器的父节点，不填则自动创建红色三角")]
    [SerializeField] private Transform beakPivot;

    public event System.Action<int> OnJumped;

    private Rigidbody rb;

#if ENABLE_INPUT_SYSTEM
    private InputAction jumpLeftAction;
    private InputAction jumpRightAction;
#endif

    private bool isGrounded = true;
    private int groundContactCount;
    private bool isCharging;
    private float chargeProgress;
    private int jumpDirection; // -1=左, 1=右
    private float jumpStartY;
    private float maxHeightThisJump;
    private bool trackingHeight;
    private int totalScore;

    private bool jumpLeftHeld;
    private bool jumpLeftHeldPrev;
    private bool jumpRightHeld;
    private bool jumpRightHeldPrev;

    private const float FacingLeftY = 180f;
    private const float FacingRightY = 0f;

    private Collider ballCollider;
    private LevelGenerator levelGen;
    private readonly List<Collider> ignoredColliders = new List<Collider>();

    private bool isFacingRight;
    private bool rotationInProgress;
    private float rotationFromY;
    private float rotationToY;

    private bool isJumping;
    private float currentJumpProgress;

    // ─────────────────── 生命周期 ───────────────────

    private void Awake()
    {
        rb = GetComponent<Rigidbody>();
        ballCollider = GetComponent<Collider>();
        levelGen = FindAnyObjectByType<LevelGenerator>();

        if (rb != null)
        {
            rb.constraints = RigidbodyConstraints.FreezeRotation;
        }

        if (beakPivot == null)
            beakPivot = CreateDefaultBeak();
        else
            beakPivot.gameObject.SetActive(true);

        SetFacingLeft();

#if ENABLE_INPUT_SYSTEM
        jumpLeftAction = new InputAction("JumpLeft", InputActionType.Button);
        jumpLeftAction.AddBinding("<Mouse>/leftButton");
        jumpLeftAction.AddBinding("<Keyboard>/leftArrow");
        jumpLeftAction.Enable();

        jumpRightAction = new InputAction("JumpRight", InputActionType.Button);
        jumpRightAction.AddBinding("<Mouse>/rightButton");
        jumpRightAction.AddBinding("<Keyboard>/rightArrow");
        jumpRightAction.Enable();
#endif
    }

    private void OnEnable()
    {
#if ENABLE_INPUT_SYSTEM
        jumpLeftAction?.Enable();
        jumpRightAction?.Enable();
#endif
    }

    private void OnDisable()
    {
#if ENABLE_INPUT_SYSTEM
        jumpLeftAction?.Disable();
        jumpRightAction?.Disable();
#endif
    }

    private void OnDestroy()
    {
#if ENABLE_INPUT_SYSTEM
        jumpLeftAction?.Dispose();
        jumpRightAction?.Dispose();
#endif
    }

    // ─────────────────── 单向平台 + 碰撞地面检测 ───────────────────

    private void OnCollisionEnter(Collision collision)
    {
        groundContactCount++;
        isGrounded = true;

        if (trackingHeight)
        {
            FinishJumpScore();
        }
    }

    private void OnCollisionExit(Collision collision)
    {
        groundContactCount--;
        if (groundContactCount <= 0)
        {
            groundContactCount = 0;
            isGrounded = false;
        }
    }

    private void FixedUpdate()
    {
        if (rb == null || ballCollider == null || isJumping) return;

        float vy = rb.linearVelocity.y;
        float ballTop = ballCollider.bounds.max.y;

        if (vy > 0.1f)
        {
            Collider[] hits = Physics.OverlapSphere(
                transform.position + Vector3.up * ballCollider.bounds.extents.y * 2f,
                ballCollider.bounds.extents.x * 1.5f
            );

            for (int i = 0; i < hits.Length; i++)
            {
                if (hits[i] == ballCollider) continue;
                if (hits[i].bounds.min.y > ballTop - 0.05f && !ignoredColliders.Contains(hits[i]))
                {
                    Physics.IgnoreCollision(ballCollider, hits[i], true);
                    ignoredColliders.Add(hits[i]);
                }
            }
        }
        else if (vy <= 0f && ignoredColliders.Count > 0)
        {
            float ballBottom = ballCollider.bounds.min.y;
            for (int i = ignoredColliders.Count - 1; i >= 0; i--)
            {
                if (ignoredColliders[i] == null)
                {
                    ignoredColliders.RemoveAt(i);
                    continue;
                }

                if (ignoredColliders[i].bounds.max.y < ballBottom)
                {
                    Physics.IgnoreCollision(ballCollider, ignoredColliders[i], false);
                    ignoredColliders.RemoveAt(i);
                }
            }
        }
    }

    // ─────────────────── Update（轮询输入）───────────────────

    private void Update()
    {
        if (transform.position.y < deathY)
        {
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
            return;
        }

        jumpLeftHeldPrev = jumpLeftHeld;
        jumpRightHeldPrev = jumpRightHeld;
        jumpLeftHeld = ReadJumpLeftInput();
        jumpRightHeld = ReadJumpRightInput();

        bool anyPressed = (jumpLeftHeld && !jumpLeftHeldPrev) || (jumpRightHeld && !jumpRightHeldPrev);
        bool anyHeld = jumpLeftHeld || jumpRightHeld;
        bool anyReleased = (!jumpLeftHeld && jumpLeftHeldPrev) || (!jumpRightHeld && jumpRightHeldPrev);

        if (anyPressed && isGrounded && !isCharging && !isJumping)
        {
            isCharging = true;
            chargeProgress = 0f;
            jumpDirection = jumpLeftHeld ? -1 : 1;
            SetChargeBarVisible(true);
        }

        if (isCharging)
        {
            chargeProgress = Mathf.Min(chargeProgress + Time.deltaTime / chargeTime, 1f);
            if (chargeBarSlider != null)
                chargeBarSlider.value = chargeProgress;
        }

        if (anyReleased && isCharging && !anyHeld)
        {
            isCharging = false;
            PerformJump();
            SetChargeBarVisible(false);
        }

        TrackHeight();
    }

    private void LateUpdate()
    {
        UpdateBeakWorldFacing();
    }

    // ─────────────────── 输入读取 ───────────────────

    private bool ReadJumpLeftInput()
    {
#if ENABLE_INPUT_SYSTEM
        if (jumpLeftAction != null && jumpLeftAction.IsPressed())
            return true;
#endif

#if ENABLE_LEGACY_INPUT_INTERFACE
        if (Input.GetMouseButton(0) || Input.GetKey(KeyCode.LeftArrow))
            return true;
#endif

        return false;
    }

    private bool ReadJumpRightInput()
    {
#if ENABLE_INPUT_SYSTEM
        if (jumpRightAction != null && jumpRightAction.IsPressed())
            return true;
#endif

#if ENABLE_LEGACY_INPUT_INTERFACE
        if (Input.GetMouseButton(1) || Input.GetKey(KeyCode.RightArrow))
            return true;
#endif

        return false;
    }

    // ─────────────────── 核心逻辑 ───────────────────

    private void PerformJump()
    {
        chargeProgress = 0f;

        if (levelGen == null) return;

        int targetCol = LevelGenerator.CENTER + jumpDirection;
        if (!levelGen.HasPlatformAt(1, targetCol)) return;

        jumpStartY = transform.position.y;
        maxHeightThisJump = jumpStartY;
        trackingHeight = true;
        isGrounded = false;
        groundContactCount = 0;

        rotationInProgress = false;
        StartDirectionRotation(jumpDirection > 0);

        // 同步触发: LevelGenerator 收到事件后执行 Shift + ScrollUp
        // 事件返回后网格已完成偏移，目标平台位于 grid[0, CENTER]
        OnJumped?.Invoke(jumpDirection);

        Vector3 targetPos = ComputeGridLandingPos();
        StartCoroutine(JumpToTarget(targetPos));
    }

    private Vector3 ComputeGridLandingPos()
    {
        float x = LevelGenerator.CENTER * levelGen.spacing;
        float y = levelGen.GetRowWorldY(0);

        GameObject platObj = levelGen.GetVisualAt(0, LevelGenerator.CENTER);
        if (platObj != null)
        {
            Collider platCol = platObj.GetComponent<Collider>();
            if (platCol != null)
                y = platCol.bounds.max.y;
            else
                y += 0.5f;
        }
        else
        {
            y += 0.5f;
        }

        float ballHalfH = ballCollider != null ? ballCollider.bounds.extents.y : 0.5f;
        return new Vector3(x, y + ballHalfH, 0f);
    }

    private IEnumerator JumpToTarget(Vector3 targetPos)
    {
        isJumping = true;
        currentJumpProgress = 0f;
        Vector3 startPos = transform.position;

        if (rb != null)
        {
            rb.linearVelocity = Vector3.zero;
            rb.isKinematic = true;
        }

        float elapsed = 0f;
        while (elapsed < jumpDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / jumpDuration);
            currentJumpProgress = t;

            Vector3 pos = Vector3.Lerp(startPos, targetPos, t);
            pos.y += Mathf.Sin(t * Mathf.PI) * jumpArcHeight;
            transform.position = pos;

            yield return null;
        }

        transform.position = targetPos;
        currentJumpProgress = 1f;

        if (rb != null)
        {
            rb.isKinematic = false;
            rb.linearVelocity = Vector3.zero;
        }

        isGrounded = true;
        isJumping = false;

        if (trackingHeight)
            FinishJumpScore();
    }

    private void TrackHeight()
    {
        if (!trackingHeight) return;

        float currentY = transform.position.y;
        if (currentY > maxHeightThisJump)
            maxHeightThisJump = currentY;
    }

    private void FinishJumpScore()
    {
        trackingHeight = false;
        float height = maxHeightThisJump - jumpStartY;
        if (height < 0.1f) return;

        int points = Mathf.RoundToInt(height * scoreMultiplier);
        totalScore += points;

        if (scoreText != null)
            scoreText.SetText("Score: {0}", totalScore);
    }

    // ─────────────────── 朝向/鸟嘴 ───────────────────

    private Transform CreateDefaultBeak()
    {
        var pivot = new GameObject("BeakPivot").transform;
        pivot.SetParent(transform);
        pivot.localPosition = Vector3.zero;
        pivot.localScale = Vector3.one;

        var beak = GameObject.CreatePrimitive(PrimitiveType.Cube);
        beak.name = "Beak";
        beak.transform.SetParent(pivot);
        beak.transform.localPosition = new Vector3(0.55f, 0f, 0f);
        beak.transform.localScale = new Vector3(0.25f, 0.15f, 0.35f);
        beak.transform.localRotation = Quaternion.identity;

        Object.Destroy(beak.GetComponent<Collider>());

        var shader = Shader.Find("Universal Render Pipeline/Lit")
            ?? Shader.Find("Standard")
            ?? Shader.Find("Unlit/Color");
        var mat = new Material(shader);
        mat.color = Color.red;
        beak.GetComponent<Renderer>().material = mat;

        return pivot;
    }

    private void SetFacingLeft()
    {
        isFacingRight = false;
        ApplyBeakWorldRotation(FacingLeftY);
    }

    /// <summary>每帧用世界旋转更新鸟嘴，避免球体物理旋转时鸟嘴跟着乱转</summary>
    private void UpdateBeakWorldFacing()
    {
        if (beakPivot == null) return;

        if (rotationInProgress)
        {
            float progress;
            if (isJumping)
            {
                progress = Mathf.Clamp01(currentJumpProgress * 2f);
            }
            else
            {
                progress = 1f;
            }

            float y = Mathf.Lerp(rotationFromY, rotationToY, progress);
            ApplyBeakWorldRotation(y);

            if (progress >= 1f)
                rotationInProgress = false;
        }
        else
        {
            float targetY = isFacingRight ? FacingRightY : FacingLeftY;
            ApplyBeakWorldRotation(targetY);
        }
    }

    private void ApplyBeakWorldRotation(float yDeg)
    {
        if (beakPivot == null) return;
        beakPivot.rotation = Quaternion.Euler(0f, yDeg, 0f);
    }

    /// <summary>根据跳跃方向决定鸟嘴朝向并启动旋转</summary>
    private void StartDirectionRotation(bool faceRight)
    {
        if (beakPivot == null) return;

        if (faceRight == isFacingRight)
            return;

        rotationInProgress = true;
        rotationFromY = isFacingRight ? FacingRightY : FacingLeftY;
        rotationToY = faceRight ? FacingRightY : FacingLeftY;
        isFacingRight = faceRight;
    }

    // ─────────────────── UI ───────────────────

    private void SetChargeBarVisible(bool visible)
    {
        if (chargeBarSlider == null) return;
        chargeBarSlider.gameObject.SetActive(visible);
        if (visible) chargeBarSlider.value = 0f;
    }

    // ─────────────────── 公共 API ───────────────────

    public int TotalScore => totalScore;
    public bool IsGrounded => isGrounded;

    public void ResetScore()
    {
        totalScore = 0;
        if (scoreText != null)
            scoreText.SetText("Score: 0");
    }
}
