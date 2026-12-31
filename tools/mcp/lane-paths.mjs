import {at,flip,heading,turn} from "./curve.mjs";

// Path point IDs, unlike coordinates, distinguish intersecting lanes.
// The snapshot can include an entire survey. Index it once per drawing.
export function laneGraph({lanes}) {
    const sections=new Map(), departing=new Map(), ports=new Set();
    function add(map,key,l) {
        if (!map.has(key)) map.set(key,[]);
        map.get(key).push(l);
    }
    function arc(l) {
        add(departing,l.from,l);
        if (l.section!=null) {
            add(sections,l.section,l);
            ports.add(l.from);
            ports.add(l.to);
        }
    }
    for (const [index,l] of lanes.entries()) {
        arc({...l,index});
        if (l.twoWay) arc({...l,index,from:l.to,to:l.from,curve:flip([l.curve])[0]});
    }
    return {sections,departing,ports};
}

// The same pair of tracks can have several valid routes through a run
// of switches. Choosing the first linked path can introduce a needless
// crossover. Rank the alternatives by steering, then have Core measure
// the chosen path precisely. Cache this estimate on the local graph.
function steering(lane) {
    if (lane.steering!=null) return lane.steering;
    let angle=0,previous,p=lane.curve[0];
    // Short game curves can have collapsed control handles. Sample
    // chords instead of taking an undefined derivative at a cut.
    for (let k=1;k<=8;k++) {
        const q=at(lane.curve,k/8);
        if (p.x===q.x && p.z===q.z) continue;
        const h=heading(p,q);
        if (previous!=null) angle+=Math.abs(turn(previous,h));
        previous=h;
        p=q;
    }
    lane.steering=angle;
    return angle;
}

// Return one through path for each entry/exit pair. Prefer movements
// marked safe by the game. No free lane changes or shortcuts.
export function lanePaths(graph,order) {
    const result=[];
    if (order.length<2) return result;
    for (const first of graph.sections.get(order[0])??[]) {
        const seen=new Set(), queue=[{lane:first,step:0,unsafe:0,angle:0}];
        while (queue.length) {
            // The frontier is normally only as wide as the carriageway.
            // Costs never decrease, so the first visit to a port with a
            // given amount of progress is the best one.
            queue.sort((a,b)=>b.unsafe-a.unsafe || b.angle-a.angle);
            const item=queue.pop(), {lane,step}=item;
            const key=step+"/"+(lane.node!=null?"node":"edge")+"/"+lane.to;
            if (seen.has(key)) continue;
            seen.add(key);
            if (step===order.length-1) {
                const path=[];
                for (let p=item;p;p=p.parent) path.push(p.lane);
                result.push(path.reverse());
                continue;
            }
            for (const next of graph.departing.get(lane.to)??[]) {
                if (next.mode!==first.mode || next.index===lane.index) continue;
                // A vehicle leaving the node at an edge port must use
                // that edge. Two U-turns do not make a through movement.
                if (lane.node!=null && next.node!=null && graph.ports.has(lane.to)) continue;
                const advances=next.section===order[step+1];
                // An edge may own several consecutive lane pieces. Once
                // we enter a node, going back to that edge is a U-turn.
                if (next.section!=null && !advances && next.section!==lane.section) continue;
                queue.push({lane:next,step:step+Number(advances),parent:item,
                    unsafe:item.unsafe+(next.unsafe?1:0),angle:item.angle+steering(next)});
            }
        }
    }
    return result;
}
