// Reuse Fusion's native QA launcher against an isolated project, never the production data junction.
const fs=require('node:fs'),path=require('node:path'),Module=require('node:module');
const fixtureRoot=path.resolve(process.env.ZIAP_COLLISION_TEST_PROJECT||'');
if(!fixtureRoot.includes(path.sep+'.codex-temp'+path.sep))throw Error('An isolated .codex-temp project is required');
const launcher=path.resolve(__dirname,'../../Fusion-Hexella-Dive/tools/qa_fhd_combat_stress_runtime.js');
const original=fs.readFileSync(launcher,'utf8'),needle='const root = path.resolve(__dirname, ".."), executable = process.argv[2];';
if(!original.includes(needle))throw Error('Native QA launcher changed; review the adapter');
const child=new Module(launcher,module);child.filename=launcher;child.paths=Module._nodeModulePaths(path.dirname(launcher));
child._compile(original.replace(needle,'const root = path.resolve(process.env.ZIAP_COLLISION_TEST_PROJECT), executable = process.argv[2];'),launcher);
