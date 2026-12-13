using System.Collections.Generic;
using MepResizer.Core.Hydraulics;
using MepResizer.Core.Network;

namespace MepResizer.Core.Sizing
{
    /// <summary>A type of the fitting's family that fits a requested size.</summary>
    public sealed class FittingTypeProposal
    {
        /// <summary>Identifier of the type in the source model.</summary>
        public string TypeKey { get; set; }

        public string TypeName { get; set; }

        /// <summary>Loss data of the proposed type, when it has any.</summary>
        public FittingLossData Loss { get; set; }

        /// <summary>
        /// True when the size of the proposed type was read from the model. False when it
        /// was predicted from parameters or names and still has to be checked.
        /// </summary>
        public bool SizeVerified { get; set; } = true;

        /// <summary>
        /// True when the family has no type per size and the item is resized by setting
        /// its connectors instead of changing its type.
        /// </summary>
        public bool ResizeConnectors { get; set; }
    }

    /// <summary>
    /// Finds the type a fitting or valve must switch to when the pipes around it change
    /// size. Implemented by the model layer; the engine works without one and then only
    /// reports that the item needs a new size.
    /// </summary>
    public interface IFittingTypeProvider
    {
        /// <summary>
        /// Returns the type of the same family that fits <paramref name="targetSizeM"/>, or
        /// null when the family has none.
        /// </summary>
        FittingTypeProposal Propose(NetworkNode node, double targetSizeM);
    }

    /// <summary>
    /// Recognises pipe fittings and accessories whose connector diameters are instance
    /// values rather than a property of a size-coded family type. Implemented by the model
    /// layer; the engine uses it to resize each connector to the pipe on that side.
    /// </summary>
    public interface IFittingConnectorProvider
    {
        /// <summary>
        /// Returns a connector-resize proposal when the item can follow the given target
        /// sizes, or null when the family needs a type of the new size.
        /// </summary>
        FittingTypeProposal ProposeConnectorResize(
            NetworkNode node,
            IDictionary<string, double> targetSizesByPort);
    }

    /// <summary>
    /// Finds the type a duct fitting, damper or air terminal must switch to when the ducts
    /// around it change size. Implemented by the model layer; the engine works without one
    /// and then only reports that the item needs a new size.
    /// </summary>
    public interface IDuctFittingTypeProvider
    {
        /// <summary>
        /// Returns the type of the same family whose connectors have
        /// <paramref name="targetSize"/>, or null when the family has none.
        /// </summary>
        FittingTypeProposal ProposeDuct(NetworkNode node, DuctSize targetSize);
    }
}
