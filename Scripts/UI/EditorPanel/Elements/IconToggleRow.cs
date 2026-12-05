using System.Collections.Generic;
using Godot;

namespace EditorPanelElements {
    //A row of icon buttons of which one is selected (e.g. the tools of the terrain panel): the value is the index of the
    //selected button; hidden buttons keep their index
    public class IconToggleRow : EditorPanelElement {
        readonly List<Godot.Button> buttons = new List<Godot.Button>();
        readonly System.Action<int> action;
        int selected = -1;

        protected override string TemplateName() {
            return "IconToggleRow";
        }

        //icons: texture paths, tooltips: one per icon
        public IconToggleRow(List<string> icons, List<string> tooltips, System.Action<int> action, Control parent, Vector2 pos, float widthFactor = 1.0f, string tag = null)
            : base("", parent, pos, widthFactor, null, tag) {
            this.action = action;
            var row = new HBoxContainer { Name = "Buttons", MouseFilter = Control.MouseFilterEnum.Pass };
            row.AddThemeConstantOverride("separation", 4);
            UILayout.SetRect(row, 0, 0.5f, 1, 0.5f, 0, 0, 0, 40);
            obj.AddChild(row);
            var group = new ButtonGroup();
            for (int i = 0; i < icons.Count; i++) {
                var index = i;
                var button = new Godot.Button {
                    Name = "Button" + i, ToggleMode = true, ButtonGroup = group, Icon = ResourceLoader.Load<Texture2D>(icons[i]),
                    ExpandIcon = true, IconAlignment = HorizontalAlignment.Center, CustomMinimumSize = new Vector2(40, 40),
                    TooltipText = i < tooltips.Count ? tooltips[i] : "", FocusMode = Control.FocusModeEnum.None
                };
                UILayout.StyleButton(button);
                button.AddThemeConstantOverride("icon_max_width", 28);
                button.Pressed += delegate { Select(index); };
                row.AddChild(button);
                buttons.Add(button);
            }
            fieldControl = row;
        }

        void Select(int index) {
            selected = index;
            if (actionEnabled) action?.Invoke(index);
        }

        public int Selected => selected;

        //selects a button (and runs the action unless actionEnabled is off)
        public override void SetValue(object value) {
            if (value is not int index || index < 0 || index >= buttons.Count) return;
            for (int i = 0; i < buttons.Count; i++) buttons[i].SetPressedNoSignal(i == index); //the group doesn't release the others without the signal
            Select(index);
        }

        public void SetButtonVisible(int index, bool visible) {
            if (index >= 0 && index < buttons.Count) buttons[index].Visible = visible;
        }

        public override void SetInteractable(bool interactable) {
            foreach (var button in buttons) button.Disabled = !interactable;
        }

        public override bool GetInteractable() {
            return buttons.Count == 0 || !buttons[0].Disabled;
        }
    }
}
