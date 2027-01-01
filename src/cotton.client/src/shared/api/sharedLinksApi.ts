import { z } from "zod";
import { getValidated, httpClient } from "./httpClient";
import { baseDtoSchema, metadataSchema } from "./schemas/node";

const sharedLinkFields = baseDtoSchema.extend({
  targetId: z.string().min(1),
  token: z.string().min(1),
  name: z.string(),
  sharedName: z.string(),
  expiresAt: z.iso.datetime({ offset: true }).nullable(),
  allowUpload: z.boolean(),
  hideFolderContent: z.boolean(),
  deleteAfterUse: z.boolean(),
  metadata: metadataSchema,
});

const sharedLinkSchema = z.discriminatedUnion("kind", [
  sharedLinkFields.extend({ kind: z.literal("Folder") }),
  sharedLinkFields.extend({
    kind: z.literal("File"),
    contentType: z.string(),
  }),
]);

const sharedLinksResponseSchema = z.object({
  serverTime: z.iso.datetime({ offset: true }),
  links: z.array(sharedLinkSchema),
});

export type SharedLink = z.infer<typeof sharedLinkSchema>;

export const sharedLinksApi = {
  list: async (includeExpired: boolean, signal: AbortSignal) => {
    const response = await getValidated(
      "/share-links",
      sharedLinksResponseSchema,
      {
        params: { includeExpired },
        signal,
      },
    );
    return {
      links: response.links,
      serverTime: Date.parse(response.serverTime),
      receivedAt: performance.now(),
    };
  },
  revoke: async ({ kind, id }: Pick<SharedLink, "kind" | "id">) => {
    await httpClient.post(`/share-links/${kind}/${id}/revoke`);
  },
};
