namespace BeautyGit;

public sealed partial class MainPage
{
    enum Dropdown { None, Template, Remote, Destination, LocalBranch, Project, LfsRemote, UiFont, CodeFont, AvatarSource, AvatarStyle, Model }
    Dropdown dropdown;
    readonly Dictionary<Dropdown,Ref<Element>> dropdownAnchors=[];

    void ToggleDropdown(Dropdown kind)=>Update(()=>dropdown=dropdown==kind?Dropdown.None:kind);
    void CloseOutsideDropdown(PointerEvent e)
    {
        if(dropdown==Dropdown.None)return;
        for(var node=e.Target;node!=null;node=node.Parent)
            if(node.HasClass("dropdown"))return;
        Update(()=>dropdown=Dropdown.None);
    }

    Div DropdownButton(Dropdown kind,string css,string value,Node? leading=null,Node? trailing=null)=>
        Hit("line dropdownControl dropdown "+css,()=>ToggleDropdown(kind),leading,T(value,"grow"),trailing,
            Icon(dropdown==kind?L.ChevronUp:L.ChevronDown,14,"muted"));

    Div DropdownChoice(string value,bool selected,Action choose,Node? icon=null,string css="")=>
        Hit("choice "+css+(selected?" chosen":""),()=>{
            dropdown=Dropdown.None;
            choose();
        },icon,T(value,"grow wrap"),selected?Icon(L.Check,15,"accent"):null);

    // The modal body scrolls. Anchor the list to its control in the popup layer
    // so opening a dropdown never moves the rest of the form or clips the last row.
    Div DropdownField(Dropdown kind,Div control,Func<Div> options,string css="")
    {
        if(!dropdownAnchors.TryGetValue(kind,out var anchor))dropdownAnchors[kind]=anchor=new();
        control.Ref=anchor;
        var field=Box("column dropdownField "+css,control);
        if(dropdown!=kind||anchor.Current is not {} element)return field;
        var list=options();
        list.Class+=" dropdown dropdownPanel";
        list.Style=FormattableString.Invariant($"width:{element.BoundingRect.Width}px");
        field.Children.Add(new AwAUI.Controls.Popup{
            Class="frame dropdownHost",
            Style=FrameStyle+"width:auto;height:auto;background-color:transparent;overflow:visible;padding:0;border:none;box-shadow:none;",
            Anchor=anchor,IsOpen=true,Align=AwAUI.Controls.Primitives.PopperAlign.Start,SideOffset=6,
            // Settings pickers keep focus on the anchor. Let the page consume Escape
            // once there, without closing the preferences page as well.
            AutoFocus=false,DismissOnPointerDownOutside=false,
            DismissOnEscape=kind is not (Dropdown.UiFont or Dropdown.CodeFont or Dropdown.AvatarSource or Dropdown.AvatarStyle),
            IsOpenChanged=open=>{if(!open&&dropdown==kind)Update(()=>dropdown=Dropdown.None);},
            Content=list
        });
        return field;
    }

    Div RemoteField(Dropdown kind,IEnumerable<string> remotes,string current,Action<string> select,string css="")
    {
        static string Label(string name)=>name=="."?"本地":name;
        return DropdownField(kind,DropdownButton(kind,"remoteChoice",Label(current),Icon(L.Cloud,15,"muted")),
            ()=>ListBox("picker opPicker",remotes.Select(name=>DropdownChoice(Label(name),name==current,
                ()=>select(name),Icon(L.Cloud,15,"muted"),"remoteOption"))),css);
    }
}
