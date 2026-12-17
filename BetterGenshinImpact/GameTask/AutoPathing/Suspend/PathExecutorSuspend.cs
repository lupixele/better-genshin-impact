using System;
using System.Collections.Generic;
using BetterGenshinImpact.GameTask.AutoPathing.Model;

namespace BetterGenshinImpact.GameTask.AutoPathing.Suspend;

//Pause logic related implementation, here mainly used for recording and resuming corresponding operations
public class PathExecutorSuspend(PathExecutor pathExecutor) : ISuspendable
{
    private bool _isSuspended;

    private bool _resuming = false;
    //Record the current relevant point array
    private (int, List<WaypointForTrack>) _waypoints;

    //Record current point
    private (int, WaypointForTrack) _waypoint;

    public bool IsSuspended => _isSuspended;

    public void Suspend()
    {
        _waypoints = pathExecutor.CurWaypoints;
        _waypoint = pathExecutor.CurWaypoint;
        _isSuspended = true;
        _resuming = false;
        //Record during pause and obtain the pause flag of the point
        pathExecutor.GetPositionAndTimeSuspendFlag = true;
    }

    //When the path is too far, check whether the map tracking point has been paused (the current point and the next point are considered to have been paused), and reset the status
    public bool CheckAndResetSuspendPoint()
    {
        if (_isSuspended || !_resuming)
        {
            return false;
        }

        if (pathExecutor.CurWaypoints == default || pathExecutor.CurWaypoint == default)
        {
            Reset();
            return false;
        }
        if (pathExecutor.CurWaypoints == _waypoints && (pathExecutor.CurWaypoint == _waypoint || (pathExecutor.CurWaypoint.Item1 - 1) == _waypoint.Item1))
        {
            return true;
        }

        Reset();
        return false;
    }

    public void Resume()
    {
        //When tentatively resuming, reset the time during movement to prevent timeout due to pause.
        pathExecutor.moveToStartTime = DateTime.UtcNow;
        _isSuspended = false;
        _resuming = true;
    }

    public void Reset()
    {
        _resuming = false;
        _waypoints = default;
        _waypoint = default;
    }
}