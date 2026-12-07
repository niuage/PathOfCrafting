using System;
using UnityEngine;

namespace Hollow.Combat
{
    [Serializable]
    public sealed class SpellbookRig
    {
        public Mesh bookMesh;
        public SpringSettings spring = new();
        [Min(0)] public float bookLead = .77f;
        public float bookSide = .43f;
        [Min(0)] public float handSide = .54f;
        [Min(.01f)] public float refillTime = .16f;

        readonly EquipmentSpring carrier=new();
        Transform book, charge;
        MeshFilter chargeMesh;
        Vector3 hand;
        float refill=1, pageFlick;
        int pending;
        RangeSkill equipped;
        ProjectileSkill Readied => equipped is FieldSkill field && field.art==FieldArt.Mirror ? field.shot : equipped as ProjectileSkill;
        public int Generation { get; private set; }
        public Vector3 ChargePosition => charge.position;
        public Vector3 Mouth => book.position+Vector3.up*.12f;

        internal void Initialize(Transform bookModel,Transform chargeModel)
        {
            book=bookModel; charge=chargeModel;
            book.GetComponent<MeshFilter>().sharedMesh=bookMesh;
            chargeMesh=charge.GetComponent<MeshFilter>();
        }

        public void Step(PracticeMotor player,RangeSkill skill,float dt,bool springs)
        {
            bool usesBook=skill is ProjectileSkill p && p.spellbook || skill is FieldSkill f && f.carriesBook;
            book.gameObject.SetActive(usesBook);
            if (equipped!=skill) { pending=0; refill=1; equipped=skill; Generation++; }
            carrier.Step(player.Hand,player.Aim,spring,dt,springs && usesBook);
            var shot=Readied;
            charge.gameObject.SetActive(usesBook && shot && pending==0);
            if (!usesBook) return;
            Vector3 side=Vector3.Cross(Vector3.up,carrier.Forward);
            float bob=Mathf.Sin(Time.time*4.6f);
            pageFlick=Mathf.MoveTowards(pageFlick,0,dt*7);
            book.SetPositionAndRotation(carrier.Position+side*bookSide+carrier.Forward*bookLead+Vector3.up*(.17f+.055f*bob),
                Quaternion.LookRotation(carrier.Forward)*Quaternion.Euler(-13-9*pageFlick,0,bob*5+12*pageFlick));
            book.localScale=new Vector3(1-.28f*pageFlick,1+.10f*pageFlick,1);
            if (!shot) return;
            chargeMesh.sharedMesh=shot.model;
            hand=player.Hand-side*handSide-carrier.Forward*.18f+Vector3.up*.14f;
            refill=Mathf.MoveTowards(refill,1,dt/refillTime);
            float arc=Mathf.Sin(refill*Mathf.PI);
            charge.position=Vector3.Lerp(Mouth,hand,Mathf.SmoothStep(0,1,refill))+Vector3.up*(.25f*arc);
            charge.rotation=Quaternion.LookRotation(player.Aim);
            charge.localScale=Vector3.one*Mathf.Lerp(.24f,1,refill);
        }

        public void Take(RangeSkill skill)
        {
            if (skill!=Readied) return;
            pending++; pageFlick=1;
            charge.gameObject.SetActive(false);
        }

        public void Release(RangeSkill skill)
        {
            if (Readied!=skill || pending==0) return;
            if (--pending==0) refill=0;
        }
    }
}
