const src=process.argv[2], out=process.argv[3];
const d=await import(src+'/dialogue.js');
const esc=s=>s==null?'null':'"'+s.replace(/\\/g,'\\\\').replace(/"/g,'\\"')+'"';
const arr=(name,list)=>`        public static readonly Quip[] ${name} = {\n`+list.map(q=>`            new Quip(${esc(q.line)}, ${esc(q.reply)}, ${q.violations?'new[]{'+q.violations.map(esc).join(', ')+'}':'null'}),`).join('\n')+`\n        };\n`;
const cs=`// AUTO-GENERATED from reference-web/dist/dialogue.js by tools/gen-dialogue.mjs. Do not paraphrase; regenerate instead.
namespace Bootman.Domain
{
    public sealed class Quip
    {
        public readonly string Line; public readonly string Reply; public readonly string[] Violations;
        public Quip(string line, string reply, string[] violations) { Line = line; Reply = reply; Violations = violations; }
        public bool Matches(string caseId) { if (Violations == null) return true; foreach (var v in Violations) if (v == caseId) return true; return false; }
    }

    public static class Dialogue
    {
        public const int WaitingRemarkAfter = ${d.WAITING_REMARK_AFTER};
${arr('DriverQuips',d.DRIVER_QUIPS)}${arr('PatientQuips',d.PATIENT_QUIPS)}${arr('WaitingQuips',d.WAITING_QUIPS)}    }
}
`;
(await import('fs')).writeFileSync(out,cs);console.log('quips',d.DRIVER_QUIPS.length,d.PATIENT_QUIPS.length,d.WAITING_QUIPS.length);
