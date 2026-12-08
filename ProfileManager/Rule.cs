namespace OriathHub.Plugins.AutoHotKeyTrigger.ProfileManager
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Linq;
    using System.Numerics;
    using OriathHub.Utils;
    using ImGuiNET;
    using Newtonsoft.Json;
    using OriathHub.Plugins.AutoHotKeyTrigger.ProfileManager.Enums;
    using OriathHub.Plugins.AutoHotKeyTrigger.ProfileManager.Component;
    using ClickableTransparentOverlay.Win32;
    using OriathHub.Plugins.AutoHotKeyTrigger.ProfileManager.DynamicConditions;
    using OriathHub.Plugins.AutoHotKeyTrigger.ProfileManager.Templates;

    /// <summary>
    ///     Abstraction for the rule condition list
    /// </summary>
    public class Rule
    {
        private int conditionToModify = -1;
        private int conditionIndexToSwap = -1;
        private static bool expand = false;
        private ConditionType newConditionType = ConditionType.AILMENT;
        private readonly Stopwatch cooldownStopwatch = Stopwatch.StartNew();
        private readonly Stopwatch followUpStopwatch = new();
        private bool followUpPending;

        [JsonProperty("Conditions", NullValueHandling = NullValueHandling.Ignore)]
        private readonly List<DynamicCondition> conditions = new();

        [JsonProperty] private float delayBetweenRuns = 0;
        [JsonProperty] private bool enableFollowUp;
        [JsonProperty] private VK followUpKey = VK.KEY_A;
        [JsonProperty] private float followUpDelaySeconds;

        /// <summary>
        ///     Enable/Disable the rule.
        /// </summary>
        public bool Enabled;

        /// <summary>
        ///     User friendly name given to a rule.
        /// </summary>
        public string Name;

        /// <summary>
        ///     Rule key to press on success.
        /// </summary>
        public VK Key;

        /// <summary>
        ///     Initializes a new instance of the <see cref="Rule" /> class.
        /// </summary>
        /// <param name="name"></param>
        [JsonConstructor]
        public Rule(string name)
        {
            this.Name = name;
        }

        /// <summary>
        ///     Initializes a new instace of the <see cref="Rule"/> class by cloning existing one
        /// </summary>
        /// <param name="other"></param>
        public Rule(Rule other)
        {
            this.delayBetweenRuns = other.delayBetweenRuns;
            this.Enabled = false;
            this.Name = $"{other.Name}1";
            this.Key = other.Key;
            this.enableFollowUp = other.enableFollowUp;
            this.followUpKey = other.followUpKey;
            this.followUpDelaySeconds = other.followUpDelaySeconds;
            this.conditions = new();
            foreach (var condition in other.conditions)
            {
                this.conditions.Add(new(condition));
            }
        }

        /// <summary>
        ///     Creates default rules that are only valid for flasks on the newly created character.
        /// </summary>
        /// <returns>List of rules that are valid for newly created player.</returns>
        public static Rule[] CreateDefaultRules()
        {
            var rules = new Rule[2];
            rules[0] = new("LifeFlask");
            rules[0].Enabled = true;
            rules[0].Key = VK.KEY_1;
            rules[0].conditions.Add(new DynamicCondition($"PlayerVitals.HP.Percent <= 80 && Flasks.Flask1.IsUsable && !Flasks.Flask1.Active"));

            rules[1] = new($"ManaFlask");
            rules[1].Enabled = true;
            rules[1].Key = VK.KEY_2;
            rules[1].conditions.Add(new DynamicCondition($"PlayerVitals.MANA.Percent <= 30 && Flasks.Flask2.IsUsable && !Flasks.Flask2.Active"));

            return rules;
        }

        /// <summary>
        ///     Clears the list of conditions
        /// </summary>
        public void Clear()
        {
            this.conditions.Clear();
        }

        /// <summary>
        ///     Displays the rule settings
        /// </summary>
        public void DrawSettings()
        {
            ImGui.Checkbox("Enable", ref this.Enabled);
            ImGui.InputText("Name", ref this.Name, 100);
            var tmpKey = this.Key;
            if (ImGuiHelper.NonContinuousEnumComboBox("Key", ref tmpKey))
            {
                this.Key = tmpKey;
            }

            this.DrawCooldownWidget();
            if (this.conditions.Count == 0)
            {
                ImGui.PushStyleColor(ImGuiCol.Text, ImGuiHelper.Color(255, 190, 60, 255));
                ImGui.TextWrapped(this.delayBetweenRuns <= 0f
                    ? "This rule has no conditions, so it would fire every frame. It stays inactive " +
                      "until you add a condition or set a cooldown above."
                    : $"This rule has no conditions: it presses {this.Key} unconditionally every " +
                      $"{this.delayBetweenRuns:0.##}s while the plugin is running.");
                ImGui.PopStyleColor();
            }

            this.DrawFollowUpSettings();
            this.DrawAddNewCondition();
            this.DrawExistingConditions();
        }

        /// <summary>
        ///     Checks the rule conditions and presses its key if conditions are satisfied
        /// </summary>
        /// <param name="logger"></param>
        public void Execute(Action<string> logger)
        {
            if (!this.Enabled)
            {
                this.CancelPendingFollowUp();
                return;
            }

            if (this.followUpPending)
            {
                if (!this.enableFollowUp || !this.conditions.TrueForAll(x => x.Evaluate()))
                {
                    this.CancelPendingFollowUp();
                    logger($"{this.Name}: follow-up action cancelled.");
                    return;
                }

                if (this.followUpStopwatch.Elapsed.TotalSeconds >= this.followUpDelaySeconds &&
                    MiscHelper.KeyUp(this.followUpKey))
                {
                    logger($"{this.Name}: sent follow-up {this.followUpKey}.");
                    this.CancelPendingFollowUp();
                }

                return;
            }

            if (this.Evaluate() && MiscHelper.KeyUp(this.Key))
            {
                logger($"{this.Name}: sent {this.Key}.");
                this.cooldownStopwatch.Restart();

                if (this.enableFollowUp)
                {
                    this.followUpPending = true;
                    this.followUpStopwatch.Restart();
                    logger($"{this.Name}: queued {this.followUpKey} in {this.followUpDelaySeconds:0.###} seconds.");
                }
            }
        }

        /// <summary>
        ///     Cancels the queued follow-up action, if any.
        /// </summary>
        public void CancelPendingFollowUp()
        {
            this.followUpPending = false;
            this.followUpStopwatch.Reset();
        }

        /// <summary>
        ///     Adds a new condition
        /// </summary>
        /// <param name="conditionType"></param>
        private void Add(ConditionType conditionType)
        {
            if (conditionType == ConditionType.DYNAMIC)
            {
                var condition = DynamicCondition.Add();
                if (condition != null)
                {
                    this.conditions.Add(condition);
                }
            }
            else
            {
                var sourceString = TemplateHelper.EnumToTemplate(conditionType);
                if (!string.IsNullOrEmpty(sourceString))
                {
                    this.conditions.Add(new(sourceString));
                }
            }
        }

        private void ModifyExistingCondition(ConditionType conditionType, int index)
        {
            if (conditionType == ConditionType.DYNAMIC)
            {
                var condition = DynamicCondition.Add();
                if (condition != null)
                {
                    this.conditions[index] = condition;
                }
            }
            else
            {
                var sourceString = TemplateHelper.EnumToTemplate(conditionType);
                if (!string.IsNullOrEmpty(sourceString))
                {
                    this.conditions[index] = new(sourceString);
                }
            }
        }

        /// <summary>
        ///     Removes a condition at a specific index.
        /// </summary>
        /// <param name="index">index of the condition to remove.</param>
        private void RemoveAt(int index)
        {
            this.conditions.RemoveAt(index);
        }

        /// <summary>
        ///     Swap two conditions.
        /// </summary>
        /// <param name="i">index of the condition to swap.</param>
        /// <param name="j">index of the condition to swap.</param>
        private void Swap(int i, int j)
        {
            // The drop target accepts a "ConditionIndex" drag from any rule's list, so the source
            // index can be -1 (drag started in another rule) or stale.
            if ((uint)i >= (uint)this.conditions.Count || (uint)j >= (uint)this.conditions.Count)
            {
                return;
            }

            (this.conditions[i], this.conditions[j]) = (this.conditions[j], this.conditions[i]);
        }

        /// <summary>
        ///     Checks the specified conditions, shortcircuiting on the first unsatisfied one
        /// </summary>
        /// <returns>true if all the rules conditions are true otherwise false.</returns>
        private bool Evaluate()
        {
            // TrueForAll is vacuously true on an empty list, so a rule with no conditions is
            // unconditional. That is a legitimate timed macro when a cooldown is set, but with the
            // default cooldown of zero it presses the key on *every* frame — which is what a rule
            // looks like for as long as it takes to configure one after clicking Add. Require a
            // cooldown before an unconditional rule may fire; DrawSettings explains this inline.
            if (this.conditions.Count == 0 && this.delayBetweenRuns <= 0f)
            {
                return false;
            }

            if (this.cooldownStopwatch.Elapsed.TotalSeconds > this.delayBetweenRuns)
            {
                if (this.conditions.TrueForAll(x => x.Evaluate()))
                {
                    return true;
                }
            }

            return false;
        }

        private void DrawCooldownWidget()
        {
            ImGui.DragFloat("Cooldown time (seconds)##DelayTimerConditionDelay", ref this.delayBetweenRuns, 0.1f, 0.0f, 30.0f);
            if (this.delayBetweenRuns > 0)
            {
                var cooldownTimeFraction = this.delayBetweenRuns <= 0f ? 1f :
                    MathF.Min((float)this.cooldownStopwatch.Elapsed.TotalSeconds, this.delayBetweenRuns) / this.delayBetweenRuns;
                ImGui.PushStyleColor(ImGuiCol.Text, ImGuiHelper.Color(200, 0, 200, 255));
                ImGui.ProgressBar(
                    (float)cooldownTimeFraction,
                    Vector2.Zero,
                    cooldownTimeFraction < 1f ? $"Cooling {(cooldownTimeFraction * 100f):0}%" : "Ready");
                ImGui.PopStyleColor();
            }
        }

        private void DrawFollowUpSettings()
        {
            ImGui.Checkbox("Enable follow-up action", ref this.enableFollowUp);
            if (!this.enableFollowUp)
            {
                return;
            }

            var selectedFollowUpKey = this.followUpKey;
            if (ImGuiHelper.NonContinuousEnumComboBox("Follow-up key", ref selectedFollowUpKey))
            {
                this.followUpKey = selectedFollowUpKey;
            }

            ImGui.DragFloat(
                "Delay before follow-up (seconds)",
                ref this.followUpDelaySeconds,
                0.05f,
                0.0f,
                5.0f);
        }

        private void DrawExistingConditions()
        {
            var isOpened = ImGui.TreeNodeEx("Existing Conditions (?)", ImGuiTreeNodeFlags.DefaultOpen);
            ImGuiHelper.ToolTip("All of the conditions needs to be true. Conditions can be moved up and " +
                "down via drag and drop when not expanded.");
            if (isOpened)
            {
                ImGui.PushItemWidth(ImGui.GetContentRegionAvail().X / 6);
                for (var i = 0; i < this.conditions.Count; i++)
                {
                    ImGui.PushID($"ConditionNo{i}");
                    if (i != 0)
                    {
                        ImGui.Separator();
                    }

                    ImGui.PushStyleColor(ImGuiCol.Button, 0);
                    if (ImGui.ArrowButton("###ExpandHideButton", (expand) ? ImGuiDir.Down : ImGuiDir.Right))
                    {
                        expand = !expand;
                    }

                    ImGui.PopStyleColor();
                    ImGui.SameLine();
                    if (expand && ImGui.SmallButton("Delete"))
                    {
                        this.RemoveAt(i);
                        ImGui.PopID();
                        break;
                    }

                    ImGui.SameLine();
                    if (expand && ImGui.SmallButton("Add Component"))
                    {
                        this.conditions[i].Add(new Wait(0));
                    }

                    ImGui.SameLine();
                    if (expand && ImGui.SmallButton("Edit Via Template"))
                    {
                        this.conditionToModify = i;
                        ImGui.OpenPopup("ModifyExistingConditionPopUp");
                    }

                    if (ImGui.BeginPopup("ModifyExistingConditionPopUp"))
                    {
                        ImGui.Text("NOTE: Click outside this popup to close it.");
                        ImGui.Text("NOTE: This Overwrites the whole condition.");
                        ImGuiHelper.EnumComboBox("Condition Type", ref this.newConditionType);
                        ImGui.Separator();
                        this.ModifyExistingCondition(this.newConditionType, this.conditionToModify);
                        ImGui.EndPopup();
                    }

                    ImGui.BeginGroup();
                    this.conditions[i].Display(expand);
                    ImGui.EndGroup();
                    if (!expand)
                    {
                        if (ImGui.IsItemHovered())
                        {
                            ImGui.GetWindowDrawList().AddRect(ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), ImGuiHelper.Color(255, 255, 0, 255));
                        }

                        if (ImGui.BeginDragDropSource(ImGuiDragDropFlags.SourceAllowNullID))
                        {
                            this.conditionIndexToSwap = i;
                            ImGui.SetDragDropPayload("ConditionIndex", IntPtr.Zero, 0);
                            ImGui.EndDragDropSource();
                        }

                        if (ImGui.BeginDragDropTarget())
                        {
                            ImGui.AcceptDragDropPayload("ConditionIndex");
                            if (ImGui.IsMouseReleased(ImGuiMouseButton.Left))
                            {
                                this.Swap(this.conditionIndexToSwap, i);
                            }

                            ImGui.EndDragDropTarget();
                        }

                        ImGui.SameLine();
                        var evaluationResult = this.conditions[i].Evaluate();
                        ImGui.TextColored(
                            evaluationResult ? new Vector4(0, 1, 0, 1) : new Vector4(1, 0, 0, 1),
                            evaluationResult ? "(true)" : "(false)");
                    }

                    ImGui.PopID();
                }

                ImGui.PopItemWidth();
                ImGui.TreePop();
            }
        }

        private void DrawAddNewCondition()
        {
            if (ImGui.Button("Add New Condition"))
            {
                ImGui.OpenPopup("AddNewConditionPopUp");
            }

            ImGui.SameLine();
            if (ImGui.Button("Clear All Conditions"))
            {
                this.Clear();
            }

            ImGui.SameLine();
            var isClicked = ImGui.Button("Merge All conditions");
            ImGuiHelper.ToolTip("This merges all the conditions into one so you " +
                "can easily copy paste it into multiple rules. Conditions with " +
                "component can not be merged so this button will create a new " +
                "condition when it encounter a component attached to the condition.");
            if (isClicked)
            {
                var newConditions = new List<DynamicCondition>();
                foreach (var condition in this.conditions)
                {
                    if (newConditions.Count == 0)
                    {
                        newConditions.Add(condition);
                        continue;
                    }

                    if (!newConditions.Last().Merge(condition))
                    {
                        newConditions.Add(condition);
                    }
                }

                this.conditions.Clear();
                this.conditions.AddRange(newConditions);
            }

            if (ImGui.BeginPopup("AddNewConditionPopUp"))
            {
                ImGui.Text("NOTE: Click outside this popup to close it.");
                ImGuiHelper.EnumComboBox("Condition Type", ref this.newConditionType);
                ImGui.Separator();
                this.Add(this.newConditionType);
                ImGui.EndPopup();
            }
        }
    }
}
