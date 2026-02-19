using System.Collections;
using System.Collections.Generic;
using UnityEngine;


public class walkDemonstrate : MonoBehaviour
  {
        [Header("Movement")]
        public float speed = 2f;
        public Transform[] targets;
        public float arriveDistance = 0.1f;
        public bool loop = false;  
        public float rotationSpeed = 5f;

        [Header("Run Control")]
        public bool isRunning = true;

        public int CurrentIndex => index;
        public bool IsFinished { get; private set; }

        private int index = 0;
        private Vector3 startPos;
        private Quaternion startRot;

        private void Awake()
        {
            startPos = transform.position;
            startRot = transform.rotation;
        }

        private void FixedUpdate()
        {
            if (!isRunning || targets == null || targets.Length == 0) return;
            if (IsFinished) return;

            if (index >= targets.Length)
            {
                if (loop)
                {
                    index = 0;
                }
                else
                {
                    IsFinished = true;
                    return;
                }
            }

            var targetPos = targets[index].position;
            transform.position = Vector3.MoveTowards(transform.position, targetPos, Time.fixedDeltaTime * speed);
Vector3 direction = (targetPos - transform.position);
direction.y = 0f;
if(direction.sqrMagnitude > 0.001f)
{
    Quaternion targetRotation = Quaternion.LookRotation(direction);
    transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, Time.fixedDeltaTime * rotationSpeed);
}
            if (Vector3.Distance(transform.position, targetPos) <= arriveDistance)
            {
                index++;
            }
        }

        public void ResetToStart()
        {
            transform.SetPositionAndRotation(startPos, startRot);
            index = 0;
            IsFinished = false;
        }
    }
