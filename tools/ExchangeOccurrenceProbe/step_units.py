"""Read bounded STEP Part21 length-unit declarations, without inferring geometry units.

Only explicit GLOBAL_UNIT_ASSIGNED_CONTEXT references are inventoried. Unsupported
unit expressions stay unknown; this does not associate PMI or shapes to contexts.
"""
from pathlib import Path
import hashlib,json,math,re,sys

PREFIX={'$':1,'.EXA.':1e18,'.PETA.':1e15,'.TERA.':1e12,'.GIGA.':1e9,'.MEGA.':1e6,'.KILO.':1e3,
    '.HECTO.':1e2,'.DECA.':1e1,'.DECI.':1e-1,'.CENTI.':1e-2,'.MILLI.':1e-3,'.MICRO.':1e-6,
    '.NANO.':1e-9,'.PICO.':1e-12,'.FEMTO.':1e-15,'.ATTO.':1e-18}

def statements(text):
    output=[];part=[];quoted=False;comment=False;i=0
    while i<len(text):
        c=text[i];next_char=text[i+1] if i+1<len(text) else ''
        if comment:
            if c=='*' and next_char=='/':comment=False;i+=2;part.append(' ');continue
            i+=1;continue
        if not quoted and c=='/' and next_char=='*':comment=True;i+=2;continue
        if c=="'":
            if quoted and next_char=="'":part.extend([c,next_char]);i+=2;continue
            quoted=not quoted
        if c==';' and not quoted:output.append(''.join(part).strip());part=[]
        else:part.append(c)
        i+=1
    if quoted or comment or ''.join(part).strip():raise ValueError('Incomplete STEP statement/string/comment')
    return output

def calls(expression,name):
    # Mask quoted strings so annotation text cannot masquerade as syntax.
    masked=re.sub(r"'(?:''|[^'])*'",lambda m:' '*len(m.group()),expression)
    for match in re.finditer(r'\b'+re.escape(name)+r'\s*\(',masked,re.I):
        start=match.end();depth=1;end=start
        while end<len(masked) and depth:
            depth+= (masked[end]=='(')-(masked[end]==')');end+=1
        if depth:raise ValueError('Unbalanced STEP expression')
        yield expression[start:end-1].strip()

def observe(text):
    if len(text)>64*1024*1024:raise ValueError('STEP declaration inventory byte budget exceeded')
    data=False;entities={};header=False
    for statement in statements(text):
        if statement.upper()=='ISO-10303-21':header=True
        if statement.upper()=='DATA':data=True;continue
        if statement.upper()=='ENDSEC':data=False;continue
        if not data:continue
        match=re.fullmatch(r'#(\d+)\s*=\s*(.*)',statement,re.S)
        if not match:raise ValueError('Unsupported DATA section syntax')
        entry=int(match[1])
        if entry in entities:raise ValueError('Duplicate STEP entity identifier')
        entities[entry]=match[2]
        if len(entities)>1000000:raise ValueError('STEP entity inventory budget exceeded')
    if not header:raise ValueError('Missing STEP Part21 header')
    def unit(entry,ancestors=()):
        if entry in ancestors or len(ancestors)>32:raise ValueError('Cyclic/excessive unit reference')
        expression=entities.get(entry)
        if expression is None:raise ValueError('Missing referenced unit entity')
        lengths=list(calls(expression,'LENGTH_UNIT'))
        if not lengths:return None
        if lengths!=['']:raise ValueError('Unsupported LENGTH_UNIT component')
        si=list(calls(expression,'SI_UNIT'))
        conversions=list(calls(expression,'CONVERSION_BASED_UNIT'))
        # These are alternative unit constructors. A malformed complex entity
        # must not gain a scale just because one branch happens to parse first.
        if len(si)+len(conversions)!=1:raise ValueError('Ambiguous or unsupported length-unit expression')
        if len(si)==1:
            match=re.fullmatch(r'(\$|\.\w+\.)\s*,\s*\.METRE\.',si[0],re.I)
            if not match or match[1].upper() not in PREFIX:raise ValueError('Unsupported SI length unit')
            return PREFIX[match[1].upper()]
        if len(conversions)!=1:raise ValueError('Unsupported length-unit expression')
        match=re.fullmatch(r"'(?:''|[^'])*'\s*,\s*#(\d+)",conversions[0],re.S)
        if not match:raise ValueError('Unsupported conversion unit reference')
        measure=entities.get(int(match[1]),'')
        measures=list(calls(measure,'LENGTH_MEASURE_WITH_UNIT')) or list(calls(measure,'MEASURE_WITH_UNIT'))
        if len(measures)!=1:raise ValueError('Unsupported conversion length measure')
        match=re.fullmatch(r'LENGTH_MEASURE\s*\(\s*([+\-\d.Ee]+)\s*\)\s*,\s*#(\d+)',measures[0],re.I)
        if not match:raise ValueError('Unsupported conversion factor')
        base=unit(int(match[2]),ancestors+(entry,))
        if base is None:raise ValueError('Conversion does not reference a length unit')
        factor=float(match[1])*base
        if not math.isfinite(factor) or factor<=0:raise ValueError('Invalid conversion factor')
        return factor
    contexts=[]
    for entry,expression in entities.items():
        for context in calls(expression,'GLOBAL_UNIT_ASSIGNED_CONTEXT'):
            if not re.fullmatch(r'\(\s*#\d+(?:\s*,\s*#\d+)*\s*\)',context):
                contexts.append(dict(contextEntity=entry,status='Unknown',note='Unsupported explicit unit context'));continue
            units=[]
            for reference in re.findall(r'#(\d+)',context):
                identifier=int(reference)
                try:
                    factor=unit(identifier)
                    if factor is not None:units.append(dict(unitEntity=identifier,metersPerUnit=factor,status='ExplicitLengthDeclaration'))
                except ValueError as error:units.append(dict(unitEntity=identifier,status='Unknown',note=str(error)))
            contexts.append(dict(contextEntity=entry,units=units))
    return dict(schemaVersion=1,basis='Explicit STEP Part21 GLOBAL_UNIT_ASSIGNED_CONTEXT syntax only',contexts=contexts,
        noContextMeans='No explicit context found by this bounded parser; no inferred millimeter unit',
        limitations=['No geometry-to-context or PMI-to-context mapping','No proof of imported XCAF unit attributes','Unsupported syntax remains unknown'])

if __name__=='__main__':
    source=Path(sys.argv[1]).resolve();target=Path(sys.argv[2]).resolve()
    if target.exists():raise FileExistsError('Preserve original unit observation')
    data=source.read_bytes();report=observe(data.decode('utf-8-sig',errors='strict'))
    report.update(input=str(source),inputSha256=hashlib.sha256(data).hexdigest().upper())
    target.write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')
