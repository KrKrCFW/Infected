using UnityEngine;

namespace Infected
{
    /// <summary>
    /// First-person carried item viewmodel: shows the USB drive or the Jerrycan in the lower-right of the
    /// camera while PlayerInventory holds it, with a light walk bob. Runtime-built procedural meshes on the
    /// Ignore Raycast layer so they never block interaction and need no scene references.
    /// </summary>
    [DisallowMultipleComponent]
    public class PlayerCarryVisual : MonoBehaviour
    {
        private const float BobAmplitude = 0.012f;
        private const float BobFrequency = 8.5f;

        private Transform root;
        private GameObject usbVisual;
        private GameObject jerrycanVisual;
        private PlayerState boundPlayer;
        private PlayerInventory boundInventory;
        private Camera boundCamera;
        private CarryItemType shown = CarryItemType.None;
        private float bobPhase;

        private void LateUpdate()
        {
            PlayerState local = PlayerState.LocalPlayer;
            if (local == null) return;

            if (!ReferenceEquals(local, boundPlayer))
            {
                boundPlayer = local;
                boundInventory = local.GetComponent<PlayerInventory>();
                boundCamera = null;
                if (root != null) Destroy(root.gameObject);
                root = null;
                usbVisual = null;
                jerrycanVisual = null;
                shown = CarryItemType.None;
            }

            if (boundCamera == null)
            {
                FirstPersonController fps = local.GetComponent<FirstPersonController>();
                boundCamera = fps != null ? fps.PlayerCamera : null;
                if (boundCamera == null) return;
                BuildUnder(boundCamera.transform);
            }

            CarryItemType carried = boundInventory != null ? boundInventory.CarriedItem : CarryItemType.None;
            if (carried != shown)
            {
                shown = carried;
                if (usbVisual != null) usbVisual.SetActive(carried == CarryItemType.UsbDrive);
                if (jerrycanVisual != null) jerrycanVisual.SetActive(carried == CarryItemType.Jerrycan);
            }

            if (root != null && shown != CarryItemType.None)
            {
                CharacterController cc = local.GetComponent<CharacterController>();
                float speed = cc != null ? cc.velocity.magnitude : 0f;
                float bobAmount = Mathf.Clamp01(speed / 4f);
                bobPhase += Time.deltaTime * BobFrequency * Mathf.Max(0.2f, bobAmount);
                float bobY = Mathf.Sin(bobPhase) * BobAmplitude * bobAmount;
                float bobX = Mathf.Cos(bobPhase * 0.5f) * BobAmplitude * 0.6f * bobAmount;
                root.localPosition = new Vector3(bobX, bobY, 0f);
            }
        }

        private void BuildUnder(Transform cameraTransform)
        {
            Transform parent = cameraTransform;
            GameObject rt = new GameObject("CarryVisualRoot");
            rt.layer = 2; // Ignore Raycast: never a raycast target for PlayerInteractor.
            rt.transform.SetParent(parent, false);
            rt.transform.localPosition = Vector3.zero;
            rt.transform.localRotation = Quaternion.identity;
            root = rt.transform;

            usbVisual = BuildUsb(rt.transform);
            jerrycanVisual = BuildJerrycan(rt.transform);
            usbVisual.SetActive(false);
            jerrycanVisual.SetActive(false);
        }

        private static GameObject NewPart(string name, Transform parent, PrimitiveType type, Vector3 localPos,
            Vector3 localScale, Vector3 euler, Material material)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.layer = 2;
            Collider col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            go.transform.localEulerAngles = euler;
            Renderer r = go.GetComponent<Renderer>();
            if (r != null && material != null) r.sharedMaterial = material;
            return go;
        }

        private static Material MakeMat(Color color, Color emission, float gloss)
        {
            Shader shader = Shader.Find("Standard");
            Material mat = new Material(shader != null ? shader : Shader.Find("Diffuse"));
            mat.color = color;
            mat.SetFloat("_Glossiness", gloss);
            if (emission.maxColorComponent > 0f)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emission);
            }
            return mat;
        }

        private static GameObject BuildUsb(Transform parent)
        {
            GameObject visual = new GameObject("UsbDriveVisual");
            visual.layer = 2;
            visual.transform.SetParent(parent, false);
            visual.transform.localPosition = new Vector3(0.27f, -0.19f, 0.42f);
            visual.transform.localEulerAngles = new Vector3(0f, -24f, 12f);
            Material body = MakeMat(new Color(0.10f, 0.11f, 0.14f), Color.black, 0.35f);
            Material metal = MakeMat(new Color(0.75f, 0.77f, 0.80f), Color.black, 0.8f);
            Material led = MakeMat(new Color(0.15f, 0.6f, 0.95f), new Color(0.15f, 0.6f, 0.95f) * 1.6f, 0.4f);

            NewPart("Body", visual.transform, PrimitiveType.Cube, Vector3.zero, new Vector3(0.05f, 0.022f, 0.115f), Vector3.zero, body);
            NewPart("Connector", visual.transform, PrimitiveType.Cube, new Vector3(0f, 0f, 0.075f), new Vector3(0.034f, 0.014f, 0.04f), Vector3.zero, metal);
            NewPart("Led", visual.transform, PrimitiveType.Sphere, new Vector3(0.012f, 0.012f, -0.03f), new Vector3(0.012f, 0.012f, 0.012f), Vector3.zero, led);
            return visual;
        }

        private static GameObject BuildJerrycan(Transform parent)
        {
            GameObject visual = new GameObject("JerrycanVisual");
            visual.layer = 2;
            visual.transform.SetParent(parent, false);
            visual.transform.localPosition = new Vector3(0.34f, -0.30f, 0.52f);
            visual.transform.localEulerAngles = new Vector3(0f, -18f, 4f);
            Material red = MakeMat(new Color(0.78f, 0.18f, 0.10f), Color.black, 0.3f);
            Material cap = MakeMat(new Color(0.20f, 0.20f, 0.22f), Color.black, 0.5f);
            Material stripe = MakeMat(new Color(0.95f, 0.78f, 0.20f), new Color(0.95f, 0.78f, 0.20f) * 0.4f, 0.3f);

            NewPart("Can", visual.transform, PrimitiveType.Cube, Vector3.zero, new Vector3(0.17f, 0.25f, 0.085f), Vector3.zero, red);
            NewPart("Cap", visual.transform, PrimitiveType.Cylinder, new Vector3(0.055f, 0.145f, 0f), new Vector3(0.045f, 0.022f, 0.045f), Vector3.zero, cap);
            NewPart("Handle", visual.transform, PrimitiveType.Cube, new Vector3(-0.03f, 0.135f, 0f), new Vector3(0.09f, 0.018f, 0.035f), Vector3.zero, cap);
            NewPart("Stripe", visual.transform, PrimitiveType.Cube, new Vector3(0f, -0.03f, -0.044f), new Vector3(0.13f, 0.035f, 0.004f), Vector3.zero, stripe);
            return visual;
        }
    }
}
