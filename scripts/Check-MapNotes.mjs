import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';

// Independent byte-level check of the exact SMF subset emitted by the EXE fixture.
const folder = process.argv[2];
const read = file => readFileSync(join(folder, file));
const report = JSON.parse(read('self-test.json'));
assert.equal(report.passed, true);

function parse(file, expected) {
    const b = read(file);
    assert.equal(b.subarray(0, 18).toString('hex'), '4d546864000000060000000101e04d54726b');
    assert.equal(b.readUInt32BE(18), b.length - 22);
    assert.equal(b.subarray(22, 29).toString('hex'), '00ff510307a120');
    let pos = 29, tick = 0;
    const events = [];
    while (pos < b.length) {
        let delta = 0, byte;
        do {
            byte = b.readUInt8(pos++);
            delta = delta * 128 + (byte & 127);
        } while (byte & 128);
        tick += delta;
        events.push([tick, b.readUInt8(pos++), b.readUInt8(pos++), b.readUInt8(pos++)]);
    }
    assert.deepEqual(events, expected ?? [
        [96,144,69,59], [288,128,69,0],
        [480,144,69,74], [672,128,69,0],
        [768,144,73,83], [1056,128,73,0],
        [1056,255,47,0]
    ]);
    return b;
}
if (report.heldOut) {
    assert.deepEqual(report.paths.map(p=>p.name), ['raw-keys','raw-strum','Other-strum']);
    for (const {name,drag} of report.paths) {
        assert.match(drag, /^[0-9a-f]{32}[\\/]WindowMix notes\.mid$/);
        // [pitch, start tick, end tick, velocity] in the deterministic fixtures.
        const keys = name === 'raw-keys';
        const all = keys
            ? [[60,154,922,47],[64,154,1037,39],[67,154,1133,32],
               [57,1421,2112,42],[60,1421,2112,38],[64,1421,2112,33]]
            : [[52,173,1517,46],[55,230,1210,39],[59,307,1018,33],[62,365,1344,38]];
        const chosen = [keys ? [61,163,931,47] : [53,182,1526,46], all[1], all[2]];
        const events = notes => {
            const result = notes.flatMap(([pitch,on,off,velocity]) =>
                [[on,144,pitch,velocity],[off,128,pitch,0]]);
            result.sort((a,b)=>a[0]-b[0] || a[1]-b[1] || a[2]-b[2]);
            return [...result,[result.at(-1)[0],255,47,0]];
        };
        parse(name+'-all.mid', events(all));
        assert.deepEqual(parse(name+'.mid', events(chosen)), parse(drag, events(chosen)));
        console.log(name, 'passed complete chord and edited Save and CF_HDROP');
    }
    for (const suffix of ['-all.mid','.mid'])
        assert.deepEqual(read('raw-strum'+suffix),read('Other-strum'+suffix));
} else {
    assert.deepEqual(report.matched.map(x => x.name), ['matched-raw', 'matched-bass']);
    for (const {name, drag, original} of report.matched) {
        assert.match(drag, /^[0-9a-f]{32}[\\/]WindowMix notes\.mid$/);
        assert.deepEqual(original.map(n => [n.Key,n.Start,n.End]), [[69,100,300],[69,500,700],[72,800,1100]]);
        assert.deepEqual(parse(name + '.mid'), parse(drag));
        console.log(name, 'passed Save and CF_HDROP, 480 PPQ, 120 BPM, pitches 69/69/73');
    }
    assert.deepEqual(read('matched-raw.mid'), read('matched-bass.mid'));
}
