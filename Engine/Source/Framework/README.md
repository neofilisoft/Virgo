# Virgo Framework boundary

This project owns Virgo's reusable MonoGame platform foundation. It currently uses the already configured `MonoGame.Framework.DesktopGL` package for windowing, graphics device, input, audio and content APIs. `VirgoFrameworkGame` centralizes display configuration for game projects and leaves simulation scheduling to `RuntimeHost`.

The upstream MonoGame source remains in the sibling development checkout and is not copied here. Copying the full framework and content pipeline would add substantial source and maintenance cost. The current Virgo project does not yet reference MonoGame's Content Builder pipeline. Add or vendor those pieces only after an explicit size and maintenance review.

`Engine/Source/External` is reserved for project-owned external integrations. No new third-party dependency is required by this framework boundary.
