import type { MetadataRoute } from "next";

import { HOME_DESCRIPTION } from "~/lib/public-copy";

export default function manifest(): MetadataRoute.Manifest {
  return {
    name: "ArdaNova",
    short_name: "ArdaNova",
    description: HOME_DESCRIPTION,
    start_url: "/dashboard",
    scope: "/",
    display: "standalone",
    background_color: "#f4efeb",
    theme_color: "#151513",
    icons: [
      {
        src: "/icon-192.png",
        sizes: "192x192",
        type: "image/png",
        purpose: "any",
      },
      {
        src: "/apple-touch-icon.png",
        sizes: "180x180",
        type: "image/png",
        purpose: "any",
      },
    ],
  };
}
