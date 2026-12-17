using UnityEngine;

namespace MakeMeFloat
{
    /// <summary>
    /// Feeds the balloon shader on the head. Look only: tells it how full of air the head is, so the
    /// rubber goes paler and lets more light through as it stretches.
    /// </summary>
    [DefaultExecutionOrder(65)] // after the visual rig has placed the head
    public class BalloonSkin : MonoBehaviour
    {
        public BalloonCharacter character;
        [Tooltip("The head mesh (uses the MakeMeFloat/Balloon shader).")]
        public SkinnedMeshRenderer head;

        static readonly int InflateId = Shader.PropertyToID("_Inflate");

        MaterialPropertyBlock _block;
        float _last = -1f;

        void Awake()
        {
            if (!character) character = GetComponent<BalloonCharacter>();
            if (!character || !head) { enabled = false; return; }
            _block = new MaterialPropertyBlock();
        }

        void LateUpdate()
        {
            var inf = character.Inflation;
            float inflate = inf ? inf.Inflate01 : 0f;
            if (Mathf.Abs(inflate - _last) < 0.002f) return;
            _last = inflate;
            head.GetPropertyBlock(_block);
            _block.SetFloat(InflateId, inflate);
            head.SetPropertyBlock(_block);
        }
    }
}
