# Annotator V1.4 UI simplification

The V1.3 and V1.4 screens were both inspected in actual Windows application
windows. The earlier top area contained the status, five navigation/review queue
buttons, six import/registry/export controls and several lines of session/progress
details before reaching the canvas. The new screen keeps one compact header,
one status row and the canvas toolbar. No annotation capability was removed.

| Existing controls | Classification | V1.4 placement / change |
|---|---|---|
| Open/import folder | Essential | Header: Open / Import folder; native picker |
| ZIP / JSON picker | Secondary | Dataset menu: Open ZIP / Manifest |
| Manifest menu, path TextBox, Open | Advanced | Dataset > Advanced: manifest path; developer access retained |
| Registry dropdown, reopen | Secondary | Dataset menu; same stable registrations |
| Resume Last Session | Essential | Header: Resume |
| Start from Beginning | Secondary | Dataset menu |
| Export Working Dataset | Essential | Header: Export working; manual, no training publication |
| Open Labeled Dataset Folder | Secondary | Dataset menu |
| Dataset name | Essential | Header: short source name / imported dataset plus image count |
| Save status, annotation status | Essential | Header and single status row; revision/dirty feedback retained |
| Detailed session and progress text | Secondary | Progress / session expander; image/visible counts always in footer |
| Search and review/status/SAM filter | Essential | Left sidebar above virtualized image list |
| Sort and source-class filters | Secondary | Left Filters / queues expander |
| Next Pending, Next SAM Failed, Next Needs Correction | Secondary | Same Filters / queues expander |
| Image list | Essential | Virtualized sidebar; every source image remains accessible |
| Select / Edit, New Polygon | Essential | Canvas toolbar: Select, Draw · N |
| Undo, Redo | Essential | Named canvas buttons with correct active history enablement |
| Delete instance (formerly in View / more) | Essential | Canvas toolbar: Delete selected; Backspace/Delete retained |
| Fit | Essential | Canvas toolbar and F shortcut |
| Class selector and Apply class | Essential | Right inspector; class IDs remain 0 pothole / 1 speed_bump |
| Mark human reviewed / corrected / approve | Essential | Review / approval section, expanded by default |
| Reviewer TextBox and approval reason | Secondary / safety | Review section; reviewer required only for approval |
| Reject / hold | Advanced, deliberate | Advanced / diagnostics; explicit confirmation dialog |
| Resolve removed extras | Advanced, deliberate | Advanced / diagnostics; explicit resolution dialog retained |
| SAM box and selected-object proposal | Secondary | MobileSAM / display expander; disabled with missing dependencies |
| Raw mask, fill, boxes, opacity | Secondary | MobileSAM / display; O shortcut retained |
| Source, quarantine details and family warning | Advanced / safety | Advanced / diagnostics; main approval reason still visible |
| SAM geometry metrics, failure reasons and bridge errors | Diagnostic | Advanced / diagnostics |
| Revision path, working TXT state and reasons | Diagnostic | Advanced / diagnostics |
| Previous / Next and position | Essential | Footer; filtered navigation preserved |
| Shortcut/tool hints | Secondary | Compact footer; full list in shortcuts document |
| OFFLINE / Select / Polygon / SAM / History repeated captions | Redundant | Removed repeated labels; title, explicit buttons and sections convey meaning |
| Obsolete functionality | None found | No feature deleted as obsolete |
| Workspace / MobileSAM setup | New secondary capability | Dataset menu; next-launch workspace selection and dependency guidance |

The right inspector scrolls independently. Advanced details are collapsible
rather than permanently competing with the canvas. Data-less editing/save
actions are disabled, so an empty workspace cannot enter a blocking draw tool.
Root keyboard dispatch remains active after buttons or menu actions; TextBoxes
keep text undo. Dirty/active-tool protections apply to dataset switches too.

Generated real-window layout checks cover 1366×768, 1093×614 logical pixels (small
laptop / scaling case), and 1920×1080. Native maximized Windows inspection was
performed on the available display. Critical save/draw buttons remain visible;
less frequent controls remain reachable through menus/scrolling. These checks
do not substitute for teammate DPI, multi-monitor or accessibility acceptance.

The source-based developer launcher remains unchanged. Ordinary users launch
the portable EXE; the interface remains a native Avalonia desktop application.
