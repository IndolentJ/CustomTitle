using FFXIVClientStructs.FFXIV.Component.GUI;

namespace CustomTitle;

internal static unsafe class NodeChain
{
    internal static bool CanHost(AtkResNode* root) =>
        root != null && root->Type == NodeType.Res && root->ParentNode == null &&
        root->ChildCount is > 0 and <= 4096 && root->ChildNode != null &&
        root->ChildNode->NextSiblingNode == null && root->ChildNode->ParentNode == root;

    internal static bool Prepend(AtkResNode* root, AtkResNode* node)
    {
        if (!CanHost(root) || node == null || node == root || node->ParentNode != null ||
            node->PrevSiblingNode != null || node->NextSiblingNode != null) return false;
        node->ParentNode = root;
        node->PrevSiblingNode = root->ChildNode;
        root->ChildNode->NextSiblingNode = node;
        root->ChildNode = node;
        root->ChildCount++;
        return true;
    }

    internal static bool TryLink(AtkResNode* root, AtkResNode* back, AtkResNode* front)
    {
        if (back == null || front == null || back == front || back->ParentNode != null ||
            front->ParentNode != null || !CanHost(root)) return false;
        var first = root->ChildNode;
        back->ParentNode = front->ParentNode = root;
        front->PrevSiblingNode = first;
        first->NextSiblingNode = front;
        front->NextSiblingNode = back;
        back->PrevSiblingNode = front;
        root->ChildNode = back;
        root->ChildCount += 2;
        return true;
    }

    internal static void InsertAbove(AtkResNode* back, AtkResNode* node)
    {
        var front = back->PrevSiblingNode;
        node->ParentNode = back->ParentNode;
        node->NextSiblingNode = back;
        node->PrevSiblingNode = front;
        front->NextSiblingNode = node;
        back->PrevSiblingNode = node;
        node->ParentNode->ChildCount++;
    }

    internal static void Unlink(AtkResNode* node)
    {
        var root = node->ParentNode;
        if (root == null) return;
        var front = node->PrevSiblingNode;
        var back = node->NextSiblingNode;
        if (root->ChildNode == node) root->ChildNode = front;
        if (front != null) front->NextSiblingNode = back;
        if (back != null) back->PrevSiblingNode = front;
        if (root->ChildCount > 0) root->ChildCount--;
        node->PrevSiblingNode = node->NextSiblingNode = node->ParentNode = null;
    }

}
