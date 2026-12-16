using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace CharacterStudio
{
    public sealed partial class CharacterStudioPlugin
    {
        private readonly List<(Material mat,string key,Color original)> _tints = new List<(Material,string,Color)>();
        private float _lastBrightness;
        private void ApplyBrightness()
        {
            float value = _activeSettings.Brightness;
            if (_tints.Count == 0)
            {
                if (value == 1f) return;
                foreach (var m in _model.GetComponentsInChildren<Renderer>(true).SelectMany(r=>r.sharedMaterials).Where(m=>m).Distinct())
                    foreach (var key in new[]{"_BaseColor","_Color","_ShadeColor","_EmissionColor","_RimColor"})
                        if (m.HasProperty(key)) _tints.Add((m,key,m.GetColor(key)));
            }
            else if (_lastBrightness == value) return;
            foreach (var t in _tints)
                if (t.mat) t.mat.SetColor(t.key,t.original * new Color(value,value,value,1f));
            _lastBrightness=value;
        }

        private bool _showTriggers;
        private static readonly string[] WorkStates = {"WorkPC","WorkBook","WorkReport"};
        private static readonly string[] WorkLabels = {"PC","Book","Report"};
        private static readonly string[] BreakStates = {"BreakMovie","BreakReadBook","BreakListenMusic","BreakTeaTime","BreakSleep","BreakForward"};
        private static readonly string[] BreakLabels = {"Watch a movie","Read a book","Listen to music","Drink tea","Sleep","Lean forward"};
        private Component _roomAI;
        private string _roomRequest, _roomStatus;
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly string[] DeskActions = {"WildTea","WildStretchFullBody","WildStretchShoulder","WildGuts","WildMemorie","WildOpenWindow","WildCloseWindow"};
        private static readonly string[] DeskLabels = {"Drink tea","Stretch","Stretch shoulders","Cheer","Reminisce","Open window","Close window"};

        private static string DeskState(Component ai)
        {
            var type=ai.GetType();
            return type.GetMethod("GetCurrentState")?.Invoke(ai,null)?.ToString();
        }

        private static bool CanPlayDeskAction(Component ai,string state)
        {
            if (!WorkStates.Contains(state) && !BreakStates.Contains(state)) return false;
            var t=ai.GetType();
            if (BreakStates.Contains(state))
            {
                var activity=t.GetField("activityService",PrivateInstance)?.GetValue(ai);
                if (activity==null || !Equals(activity.GetType().GetProperty("IsInTransition")?.GetValue(activity),false)
                    || !Equals(activity.GetType().GetProperty("IsWorking")?.GetValue(activity),false)) return false;
            }
            return Equals(t.GetProperty("IsUse")?.GetValue(ai),true)
                && Equals(t.GetProperty("IsMovingLocation")?.GetValue(ai),false)
                && Equals(t.GetProperty("IsPlayingPomodoroAction")?.GetValue(ai),false)
                && t.GetProperty("CurrentUpdateState")?.GetValue(ai)?.ToString()=="Idle";
        }

        private void DrawRoomActions(Animator animator)
        {
            var service=animator.GetComponents<Component>().FirstOrDefault(c=>c && c.GetType().FullName=="Bulbul.HeroineService");
            _roomAI=service ? service.GetType().GetField("_heroineAI",PrivateInstance)?.GetValue(service) as Component : null;
            if (!_roomAI) { GUILayout.Label("Room controller unavailable.",_muted); return; }
            var state=DeskState(_roomAI);
            bool ready=CanPlayDeskAction(_roomAI,state);
            GUILayout.Label("Current activity: "+state,_sectionStyle);
            if (BreakStates.Contains(state))
            {
                GUILayout.Label("BREAK ACTIVITIES",_sectionStyle);
                GUILayout.Label(ready ? "Start a Pomodoro at the desk for work actions." : "Wait for the current action to finish.",_muted);
                if (!string.IsNullOrEmpty(_roomStatus)) GUILayout.Label(_roomStatus,_muted);
                bool wasEnabled=GUI.enabled;
                bool pc=HasPcLayout(_roomAI);
                for(int i=0;i<BreakStates.Length;i++)
                {
                    bool selected=state==BreakStates[i];
                    bool blocked=BreakStates[i]=="BreakForward" && !pc;
                    GUI.enabled=wasEnabled && ready && !blocked;
                    if (GUILayout.Button(BreakLabels[i]+(blocked ? " (PC desk only)" : ""),
                        selected ? _visibleButtonStyle : _buttonStyle,GUILayout.Height(32)) && !selected)
                        _roomRequest=BreakStates[i];
                }
                GUI.enabled=wasEnabled;
                return;
            }
            GUILayout.Label(ready ? "Break activities appear during a desk break." :
                state=="WorkPC" || state=="WorkBook" || state=="WorkReport"
                    ? "Wait for the current action to finish."
                    : "Return to the desk for work or break activities.",_muted);
            if (!string.IsNullOrEmpty(_roomStatus)) GUILayout.Label(_roomStatus,_muted);
            bool enabled=GUI.enabled;
            GUI.enabled=enabled && ready;
            GUILayout.BeginHorizontal();
            for(int i=0;i<WorkStates.Length;i++)
            {
                bool selected=state==WorkStates[i];
                if(GUILayout.Button(WorkLabels[i],selected ? _visibleButtonStyle : _buttonStyle,GUILayout.Height(34)) && !selected)
                    _roomRequest=WorkStates[i];
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(6);
            for(int i=0;i<DeskActions.Length;i++)
                if(GUILayout.Button(DeskLabels[i],_buttonStyle,GUILayout.Height(32))) _roomRequest=DeskActions[i];
            GUI.enabled=enabled;
        }

        private static bool HasPcLayout(Component ai)
        {
            var selector=ai.GetType().GetField("_nextActionSelector",PrivateInstance)?.GetValue(ai);
            var check=selector?.GetType().GetMethod("IsSameCurrentDeskType",PrivateInstance);
            if (check==null) return false;
            var pc=Enum.Parse(check.GetParameters()[0].ParameterType,"WorkPC");
            return Equals(check.Invoke(selector,new[]{pc}),true);
        }

        private void QueueBreak(Component ai,string previous,string request,MethodInfo prepare,FieldInfo next)
        {
            var selector=ai.GetType().GetField("_nextActionSelector",PrivateInstance)?.GetValue(ai);
            var type=selector?.GetType();
            var candidates=type?.GetField("_candidateBreakList",PrivateInstance);
            var probability=type?.GetField("_breakSleepOccurrenceProbability");
            var want=type?.GetMethod("WantChangeBreakAction",new[]{typeof(bool)});
            var update=type?.GetMethod("UpdateNextBreakAction",new[]{typeof(bool)});
            if (candidates==null || probability==null || want==null || update==null)
                throw new MissingMemberException("Break selection unavailable");
            var choice=Enum.Parse(candidates.FieldType.GetGenericArguments()[0],request);
            var activity=ai.GetType().GetField("activityService",PrivateInstance).GetValue(ai);
            var generation=activity.GetType().GetProperty("Generation");
            var original=generation.GetValue(activity);
            var args=new object[]{false};
            prepare.Invoke(ai,args);
            var resume=(Action)next.GetValue(ai);
            if (resume==null) throw new InvalidOperationException("No break callback");
            next.SetValue(ai,(Action)(()=>
            {
                if (!ai) return;
                next.SetValue(ai,resume);
                try
                {
                    if (DeskState(ai)==previous && Equals(original,generation.GetValue(activity))
                        && Equals(activity.GetType().GetProperty("IsWorking").GetValue(activity),false)
                        && Equals(activity.GetType().GetProperty("IsInTransition").GetValue(activity),false)
                        && (request!="BreakForward" || HasPcLayout(ai)))
                    {
                        // Prepare and commit read the same first candidate. Use a copy so a
                        // conversation or drink refill can take priority without losing the queue.
                        var saved=(System.Collections.IList)candidates.GetValue(selector);
                        var ordered=(System.Collections.IList)Activator.CreateInstance(candidates.FieldType);
                        ordered.Add(choice);
                        foreach(var item in saved) if (!Equals(item,choice)) ordered.Add(item);
                        var chance=probability.GetValue(selector);
                        try
                        {
                            candidates.SetValue(selector,ordered);
                            if (request=="BreakSleep") probability.SetValue(selector,100);
                            want.Invoke(selector,args);
                            update.Invoke(selector,args);
                            var run=resume;
                            resume=null;
                            run();
                        }
                        finally
                        {
                            probability.SetValue(selector,chance);
                            if (ordered.Contains(choice)) candidates.SetValue(selector,saved);
                        }
                    }
                }
                catch(Exception ex) { _log.LogWarning(ex); }
                finally { resume?.Invoke(); }
                if (!ai) return;
                _roomStatus="Requested "+request+" | Now "+DeskState(ai);
                _log.LogInfo("Break action "+previous+" -> "+_roomStatus);
            }));
            _roomStatus="Waiting for "+previous+" to finish";
            _log.LogInfo("Queued break action "+request);
        }

        private void ProcessRoomAction()
        {
            var ai=_roomAI;
            var request=_roomRequest;
            _roomRequest=null;
            try
            {
                if (!ai || !CanPlayDeskAction(ai,DeskState(ai)) || BreakStates.Contains(request)!=BreakStates.Contains(DeskState(ai)))
                { _roomStatus="Activity changed. Try again at the desk."; return; }
                var t=ai.GetType();
                var next=t.GetField("_changeNextAction",PrivateInstance);
                var finish=t.GetMethod("StartNextActionReady",PrivateInstance);
                var change=t.GetMethod("DebugChangeState");
                var prepare=t.GetMethod("ChangeCurrentMatcheAction",new[]{typeof(bool)});
                if (next?.FieldType!=typeof(Action) || finish==null || change==null || prepare==null)
                    throw new MissingMemberException("Room action API unavailable");
                var previous=DeskState(ai);
                if (BreakStates.Contains(request))
                {
                    QueueBreak(ai,previous,request,prepare,next);
                    return;
                }
                bool switching=WorkStates.Contains(request);
                string DeskName(string work) => work=="WorkPC" ? "Pc" : work.Substring(4);
                var transition=switching ? "From"+DeskName(previous)+"To"+DeskName(request) : request;
                var action=Enum.Parse(change.GetParameters()[0].ParameterType,transition);
                var selector=t.GetField("_nextActionSelector",PrivateInstance)?.GetValue(ai);
                var checkDesk=selector?.GetType().GetMethod("IsSameCurrentDeskType",PrivateInstance);
                var currentWork=selector?.GetType().GetField("_currentWork",PrivateInstance);
                var nextWork=selector?.GetType().GetField("_nextWork",PrivateInstance);
                var pending=selector?.GetType().GetField("_isNeedChangeLayoutAction",PrivateInstance);
                var destination=switching ? Enum.Parse(action.GetType(),request) : null;
                if (switching && (currentWork==null || nextWork==null || pending==null || checkDesk==null ||
                    !Equals(checkDesk.Invoke(selector,new[]{Enum.Parse(action.GetType(),previous)}),true)))
                {
                    _roomStatus="Desk layout unavailable or changing.";
                    return;
                }
                // Let the game finish the current activity and retain its generation-checked resume callback.
                prepare.Invoke(ai,new object[]{false});
                var resume=(Action)next.GetValue(ai);
                if (resume==null) throw new InvalidOperationException("No resume callback");
                next.SetValue(ai,(Action)(()=>
                {
                    if (!ai) return;
                    next.SetValue(ai,resume);
                    if (DeskState(ai)!=previous || Equals(t.GetProperty("IsMovingLocation")?.GetValue(ai),true))
                    {
                        _roomStatus="Room changed. Action cancelled.";
                        resume();
                        return;
                    }
                    try
                    {
                        change.Invoke(ai,new[]{action});
                        next.SetValue(ai,(Action)(() =>
                        {
                            next.SetValue(ai,resume);
                            // Only commit the selection if the animation actually changed the props.
                            if (switching)
                            {
                                try
                                {
                                    if (Equals(checkDesk.Invoke(selector,new[]{destination}),true))
                                    {
                                        currentWork.SetValue(selector,destination);
                                        nextWork.SetValue(selector,destination);
                                        pending.SetValue(selector,false);
                                    }
                                    else _log.LogWarning("Desk did not reach "+request+" after "+transition);
                                }
                                catch(Exception ex) { _log.LogWarning(ex); }
                            }
                            resume();
                            if (!ai) return;
                            _roomStatus="After "+request+"  /  "+DeskState(ai);
                            _log.LogInfo("Room action resume callback: "+_roomStatus);
                        }));
                        finish.Invoke(ai,null);
                        _roomStatus="Last requested  /  "+request;
                        _log.LogInfo("Room action "+request+" entered "+DeskState(ai));
                    }
                    catch(Exception ex)
                    {
                        _roomStatus="Action failed. Resuming activity.";
                        _log.LogWarning(ex);
                        next.SetValue(ai,resume);
                        resume();
                    }
                }));
                _roomStatus="Waiting for current activity to finish";
                _log.LogInfo("Queued room action "+request);
            }
            catch(Exception ex) { _roomStatus="Room action unavailable. Check log."; _log.LogWarning(ex); }
        }
    }
}
