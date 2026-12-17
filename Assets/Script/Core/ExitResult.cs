using System.Collections;
using UnityEngine;

namespace Assets.Script.Core {
    public enum ExitResult {
        Refused,  // a feature keeps the block from leaving right now
        Consumed, // a feature used up the exit (e.g. a stack peeled a layer): the block stays on the board
        Allowed,  // the block leaves the board

    }
}