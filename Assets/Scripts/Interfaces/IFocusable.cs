using UnityEngine;

public interface IFocusable
{
    Transform GetFocusCameraPoint();
    Transform GetItemStartPoint();
    Transform GetSnapTargetTransform();
    float GetSnapDistance();

    void OnFocusEnter();
    void OnFocusExit();
    void OnItemSnapped(GameObject item);
}
