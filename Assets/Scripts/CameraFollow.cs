using UnityEngine;

public class CameraFollow : MonoBehaviour
{
    [Tooltip("跟随目标，不填则自动查找 PlayerJump")]
    public Transform target;

    [Tooltip("视野内至少能看到多少层平台")]
    public int minVisibleLayers = 4;

    [Tooltip("Y 方向偏移（相机高于玩家多少单位），0 表示自动计算")]
    public float yOffset = 0f;

    [Tooltip("跟随平滑速度，越大越快")]
    [Range(1f, 20f)]
    public float smoothSpeed = 5f;

    private LevelGenerator levelGenerator;
    private Camera cam;
    private float cameraZ;
    private float resolvedYOffset;

    private void Start()
    {
        if (target == null)
        {
            var pj = FindAnyObjectByType<PlayerJump>();
            if (pj != null) target = pj.transform;
        }

        levelGenerator = FindAnyObjectByType<LevelGenerator>();
        cam = GetComponent<Camera>();

        CalculateCameraParams();

        if (target != null)
        {
            float desiredX = levelGenerator != null ? levelGenerator.GridCenterX : target.position.x;
            transform.position = new Vector3(desiredX, target.position.y + resolvedYOffset, cameraZ);
        }
    }

    private void CalculateCameraParams()
    {
        if (cam == null || levelGenerator == null)
        {
            cameraZ = -15f;
            resolvedYOffset = yOffset > 0f ? yOffset : 5f;
            return;
        }

        float spacing = levelGenerator.spacing;
        float gridWidth = (levelGenerator.columns - 1) * spacing;
        float halfFovRad = cam.fieldOfView * 0.5f * Mathf.Deg2Rad;
        float tanHalfFov = Mathf.Tan(halfFovRad);

        float neededHalfWidth = gridWidth * 0.65f;
        float zForWidth = neededHalfWidth / (tanHalfFov * cam.aspect);

        float neededHalfHeight = minVisibleLayers * spacing * 0.65f;
        float zForHeight = neededHalfHeight / tanHalfFov;

        cameraZ = -Mathf.Max(zForWidth, zForHeight, 10f);

        if (yOffset > 0f)
        {
            resolvedYOffset = yOffset;
        }
        else
        {
            float visibleHalfHeight = Mathf.Abs(cameraZ) * tanHalfFov;
            resolvedYOffset = visibleHalfHeight * 0.35f;
        }
    }

    private void LateUpdate()
    {
        if (target == null) return;

        float desiredX = levelGenerator != null
            ? levelGenerator.GridCenterX
            : target.position.x;

        Vector3 desiredPos = new Vector3(
            desiredX,
            target.position.y + resolvedYOffset,
            cameraZ
        );

        transform.position = Vector3.Lerp(transform.position, desiredPos, smoothSpeed * Time.deltaTime);
    }
}
