// DreamOrb: sammelbarer Fiebertraum-Orb, dreht sich und schwebt.
using UnityEngine;

public class DreamOrb : MonoBehaviour
{
    public float spinSpeed = 45f;
    public float bobHeight = 0.25f;
    public bool collected;

    Vector3 basePos;

    void Awake()
    {
        basePos = transform.position;
    }

    void Update()
    {
        if (collected) return;
        transform.Rotate(0f, spinSpeed * Time.deltaTime, 0f);
        transform.position = basePos + Vector3.up * (Mathf.Sin(Time.time * 2f) * bobHeight);
    }
}