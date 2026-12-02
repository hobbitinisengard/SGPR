using System;
using UnityEngine;
using UnityEngine.UI;

public partial class EditorPanel
{
    public Image splineButtonImage;

    public void SwitchToSpline()
    {
        if (mode != Mode.Spline) SwitchTo(Mode.Spline);
    }

    void OpenSplineMode()
    {
        DeselectIconAndRemoveCurrentTile();
        currentTile = null;
        selector.Reset(true);
        currentTilesPanel.gameObject.SetActive(false);
        flyCamera.GetComponent<Camera>().cullingMask |= 1 << F.I.connectorLayer;
        if (splineButtonImage) splineButtonImage.color = Color.green;
    }

    void CloseSplineMode()
    {
        DeselectIconAndRemoveCurrentTile();
        currentTile = null;
        selector.Reset(true);
        currentTilesPanel.gameObject.SetActive(false);
        flyCamera.GetComponent<Camera>().cullingMask &= ~(1 << F.I.connectorLayer);
        if (splineButtonImage) splineButtonImage.color = Color.white;
    }

    void UpdateSplineMode()
    {
        if (uiTest.PointerOverUI())
        {
            if (Input.GetMouseButtonDown(1) && selector.a && selector.b)
            {
                // Return to element categories without losing the selected endpoints.
                DeselectIconAndRemoveCurrentTile();
                currentTile = null;
                SwitchCurrentPanelTo(TilesMain);
            }
            return;
        }
        if (!Input.GetMouseButtonDown(0)) return;
        if (selector.a && selector.b)
        {
            if (!currentTile || !currentTile.GetComponent<TileSplineDeformer>()) return;
            var portA = currentTile.transform.GetChild(1).GetComponent<Connector>();
            var portB = currentTile.transform.GetChild(2).GetComponent<Connector>();
            // Explicit links avoid relying on trigger callbacks after the deformation.
            portA.connection = selector.a;
            selector.a.connection = portA;
            portB.connection = selector.b;
            selector.b.connection = portB;
            currentTile.SetPlaced();
            portA.DisableCollider(); portB.DisableCollider();
            selector.a.DisableCollider(); selector.b.DisableCollider();
            currentTile = null; // The placed tile must survive preview cleanup.
            SetPathClosed(false);
            DeselectIconAndRemoveCurrentTile();
            if (currentTileButton) currentTileButton.GetComponent<Image>().sprite = elementSprite;
            selector.Reset(true);
            currentTilesPanel.gameObject.SetActive(false);
            return;
        }
        Ray ray = Camera.main.ScreenPointToRay(Input.mousePosition);
        if (!Physics.Raycast(ray, out var hit, Mathf.Infinity, 1 << F.I.connectorLayer)) return;
        var connector = hit.transform.GetComponent<Connector>();
        if (!connector || !connector.tile.placed || connector.connection || connector.marked ||
            connector == selector.a) return;
        if (!selector.a)
        {
            selector.a = connector;
            connector.Colorize(Connector.red);
        }
        else
        {
            if (Vector3.Distance(selector.a.transform.position, connector.transform.position) < .01f) return;
            selector.b = connector;
            connector.Colorize(Connector.red);
            currentTilesPanel.gameObject.SetActive(true);
        }
    }

    void FitSplinePreview()
    {
        if (!currentTile) return;
        if (!selector.a || !selector.b)
        {
            RejectSplinePreview();
            return;
        }
        var root = currentTile.transform;
        Vector3 start = selector.a.transform.position;
        Vector3 end = selector.b.transform.position;
        root.position = (start + end) * .5f;
        float handleLength = Vector3.Distance(start, end) / 3f;
        var data = new TileSplineData {
            start = root.InverseTransformPoint(start),
            controlA = root.InverseTransformPoint(start + TileSplineDeformer.Outward(selector.a) * handleLength),
            controlB = root.InverseTransformPoint(end + TileSplineDeformer.Outward(selector.b) * handleLength),
            end = root.InverseTransformPoint(end),
            startUp = root.InverseTransformDirection(selector.a.transform.forward),
            endUp = root.InverseTransformDirection(selector.b.transform.forward)
        };
        try
        {
            var deformer = currentTile.gameObject.AddComponent<TileSplineDeformer>();
            if (!deformer.Apply(data, out _)) { RejectSplinePreview(); return; }
            currentTile.gameObject.SetActive(true);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            RejectSplinePreview();
        }
    }

    void RejectSplinePreview()
    {
        DeselectIconAndRemoveCurrentTile();
        currentTile = null;
    }
}
