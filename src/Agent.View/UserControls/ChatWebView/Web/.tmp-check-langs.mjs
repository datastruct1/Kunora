import { bundledLanguagesInfo } from 'shiki';

const ids = bundledLanguagesInfo.map((x) => x.id);
const hit = ids.filter((x) => /iec|plc|scl|stl|awl|structured|ladder|s7|st$/i.test(x));
console.log('matches:', hit.join(',') || 'NONE');
console.log('total languages:', ids.length);
console.log('has "st":', ids.includes('st'), '| has "scl":', ids.includes('scl'), '| has "structured-text":', ids.includes('structured-text'));
