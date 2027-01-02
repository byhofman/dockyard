namespace Dockyard.Dashboard.Features.Resources;

// What the disk screen measures and prunes, in the order Remove all unused removes them: stopped containers first, so the
// images and volumes only they used are unused by then.
enum DiskKind { Containers, Images, Volumes, BuildCache }
