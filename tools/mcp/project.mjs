import {readFile} from "node:fs/promises";
import {z} from "zod/v4";
import {intent} from "./design-schema.mjs";
import {exportIntent} from "./bindings.mjs";

// A snapshot of the site before construction. Keep its full terrain grid,
// network catalog and obstacle geometry. Never carry the live city token or
// a build permission into an offline file.
const number=z.number();
const grid=z.array(z.array(number).min(2)).min(2);
const list=z.array(z.looseObject({}));
const project=z.strictObject({
    schema:z.literal("noodle.project/1"),intent,
    site:z.object({
        flat:z.boolean().optional(),ground:number.optional(),leftHandTraffic:z.boolean(),
        center:z.object({x:number,z:number,y:number.optional()}),radius:number.positive(),
        heights:grid,waterDepths:grid.optional(),roads:list,objects:list,catalog:list.optional()
    })
});

export function snapshot(spec,site) {
    return project.parse({schema:"noodle.project/1",intent:exportIntent(spec,site),site});
}

export async function readProject(path) {
    const data=JSON.parse((await readFile(path,"utf8")).replace(/^\uFEFF/,""));
    return project.parse(data.project??data);
}
