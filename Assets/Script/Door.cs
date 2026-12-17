using System.Collections.Generic;
using Assets.Script.Helper;
using Assets.Script.LevelFolder;
using DG.Tweening;
using UnityEngine;

namespace Assets.Script {

    // One door on the board edge. LevelBuilder spawns its pieces and hands them over here;
    // the door owns how it looks. A locked door is drawn in a darker tone of its color
    // and brightens once enough blocks have left the board (DoorData.exitsToUnlock) and,
    // for a key door, its key has flown in (DoorData.keyId). One key opens one door.
    // Whether a block may actually leave is decided by BoardState, from the same DoorData rule.
    public class Door : MonoBehaviour {

        const float LockedDarken = 0.6f;

        public DoorData Data { get; private set; }
        public bool IsLocked { get; private set; }

        // A key is on its way here, so no other key should pick this door.
        public bool KeyIncoming { get; private set; }

        // Middle of the door, in world space. Where a flying key aims.
        public Vector3 Center {
            get {
                Vector3 sum = Vector3.zero;
                int count = 0;
                foreach ( var piece in pieces ) {
                    if ( piece == null ) continue;
                    sum += piece.transform.position;
                    count++;
                }
                return count > 0 ? sum / count : transform.position;
            }
        }

        readonly List<GameObject> pieces = new List<GameObject>();
        LevelEvents events;
        bool listening;
        Color tint;

        public void Initialize( DoorData data, LevelEvents levelEvents, IEnumerable<GameObject> doorPieces ) {
            Data = data;
            events = levelEvents;
            tint = BlockColorPalette.ToColor(data.color);
            pieces.Clear();
            pieces.AddRange(doorPieces);

            IsLocked = !data.IsOpen(events);
            ApplyTint();
            if ( IsLocked && events != null ) Listen(true);
        }

        // True if a key with this id should go to this door: it needs that key and hasn't got or been sent one.
        public bool WantsKey( int keyId ) =>
            Data.NeedsKey && Data.keyId == keyId && !KeyIncoming && (events == null || !events.HasKeyFor(Data));

        // Call when a key starts flying here, so a second key with the same id doesn't pick this door too.
        public void ExpectKey() => KeyIncoming = true;

        // The key arrived. Opens the door if nothing else (exitsToUnlock) still holds it shut.
        public void ReceiveKey() {
            KeyIncoming = false;
            events?.RaiseKeyDelivered(Data);
        }

        void Listen( bool on ) {
            if ( events == null || listening == on ) return;
            listening = on;
            if ( on ) {
                events.BlockExited += OnBlockExited;
                events.KeyDelivered += OnKeyDelivered;
            }
            else {
                events.BlockExited -= OnBlockExited;
                events.KeyDelivered -= OnKeyDelivered;
            }
        }

        void OnBlockExited( Block exited ) => Refresh();
        void OnKeyDelivered( DoorData door ) => Refresh();

        void Refresh() {
            if ( !IsLocked || !Data.IsOpen(events) ) return;
            IsLocked = false;
            Listen(false);
            ApplyTint();
            PlayUnlock();
        }

        void ApplyTint() {
            Color color = IsLocked ? Color.Lerp(tint, Color.black, LockedDarken) : tint;
            foreach ( var piece in pieces ) {
                if ( piece != null ) RendererTint.Apply(piece, color);
            }
        }

        void PlayUnlock() {
            foreach ( var piece in pieces ) {
                if ( piece == null ) continue;
                piece.transform.DOKill(true);
                piece.transform.DOPunchScale(Vector3.one * 0.3f, 0.35f, 6, 0.5f).SetLink(piece);
            }
        }

        void OnDestroy() => Listen(false);
    }
}
