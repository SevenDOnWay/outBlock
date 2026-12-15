using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace Assets.Script {
    public interface IDraggableBlock {

        Transform Transform { get; }

        // Return false while the block can't be grabbed: exiting through a door, frozen, locked, etc.
        bool CanDrag { get; }
    }
}
