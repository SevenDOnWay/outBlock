using System;
using System.Collections.Generic;
using Assets.Script.LevelFolder;
using DG.Tweening;
using UnityEngine;

namespace Assets.Script.Features {

    [Serializable]
    public class KeyFeatureData : BlockFeatureData {
        [Tooltip("Opens every door with this keyId once this block leaves the board.")]
        [Min(1)] public int keyId = 1;

        public override string EditorBadge => $"K{keyId}";

        public override void Validate( LevelSO level, BlockData block, List<string> errors ) {
            bool opensSomething = false;
            foreach ( var door in level.doors ) {
                if ( door != null && door.keyId == keyId ) { opensSomething = true; break; }
            }
            if ( !opensSomething ) errors.Add($"Block {block.id}: Key {keyId} has no door with keyId {keyId}.");
        }

        public override void Apply( Block block, BuildContext context ) =>
            Attach<KeyFeature>(block, context).Init(this);
    }

    // The block carries a key. When it leaves the board, the key flies to one door with the same keyId
    // (the first one still waiting for a key) and unlocks it on arrival. One key opens one door.
    public class KeyFeature : BlockFeature {

        public const string VisualKey = "Key";
        static readonly Color Gold = new Color(1f, 0.78f, 0.15f);

        const float FlyDuration = 0.6f;
        const float JumpPower = 1.2f;

        public int KeyId { get; private set; }

        GameObject icon;

        internal void Init( KeyFeatureData data ) {
            KeyId = data.keyId;
            // A small gold bar in a corner of the top face, clear of the lock icon and the stack pyramid.
            icon = SpawnVisual(VisualKey, PrimitiveType.Cube, new Vector3(0.3f, 0.08f, 0.12f),
                               new Vector3(0.22f, Block.CellTop + 0.04f, -0.32f), Gold);
            Events.BlockExited += HandleBlockExited;
        }

        void HandleBlockExited( Block exited ) {
            if ( exited != Block ) return;
            Events.BlockExited -= HandleBlockExited;

            Door target = FindTargetDoor();
            if ( target == null ) return;
            target.ExpectKey();
            FlyTo(target);
        }

        Door FindTargetDoor() {
            foreach ( var door in Context.Builder.Doors ) {
                if ( door != null && door.WantsKey(KeyId) ) return door;
            }
            return null;
        }

        // The key leaves the block (which is sliding out and shrinking), arcs over the board into the door,
        // and the door unlocks when it lands.
        void FlyTo( Door door ) {
            if ( icon == null ) {
                door.ReceiveKey();
                return;
            }

            GameObject key = icon;
            icon = null;
            Transform tr = key.transform;
            tr.SetParent(Block.transform.parent, true);
            tr.DOKill();

            Vector3 landing = door.Center + Vector3.up * 0.2f;
            DOTween.Sequence()
                .Append(tr.DOScale(tr.localScale * 1.6f, 0.15f).SetEase(Ease.OutBack))
                .Append(tr.DOJump(landing, JumpPower, 1, FlyDuration).SetEase(Ease.InOutQuad))
                .Join(tr.DORotate(new Vector3(0f, 360f, 0f), FlyDuration, RotateMode.FastBeyond360).SetRelative())
                .AppendCallback(door.ReceiveKey)
                .Append(tr.DOScale(Vector3.zero, 0.15f).SetEase(Ease.InBack))
                .SetLink(key)
                .OnComplete(() => { if ( key != null ) Destroy(key); });
        }

        void OnDestroy() {
            if ( Context != null ) Events.BlockExited -= HandleBlockExited;
        }
    }
}
