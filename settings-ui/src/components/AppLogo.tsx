export function AppLogo({ className }: { className: string }) {
  return (
    <img
      src="/Assets/AppIcon/TaskbarLyrics.svg"
      alt=""
      draggable={false}
      className={`block shrink-0 select-none ${className}`}
    />
  );
}
